namespace Masicalan.Core

open FParsec

module Parser =

    // Cスタイルのブロックコメントをスキップするパーサ
    let blockComment = pstring "/*" >>. manyCharsTill anyChar (pstring "*/") >>% ()

    // // で始まる行コメントをスキップするパーサ
    let lineComment = pstring "//" >>. skipManySatisfy (fun c -> c <> '\n' && c <> '\r') >>% ()

    // @で始まる行（行頭に@がある場合）を丸ごとスキップするパーサ
    // 行の最初の文字が '@' のときだけマッチし、その行を最後まで読み飛ばす
    let metaLine : Parser<unit, unit> =
        getPosition
        >>= fun pos ->
            if pos.Column = 1 then
                pchar '@' >>. skipManySatisfy (fun c -> c <> '\n' && c <> '\r') >>% ()
            else
                fail "not-meta-line"

    // 空白文字（改行含む）を unit に変換するヘルパー
    let whitespaceChar = anyOf [' '; '\t'; '\r'; '\n'] >>% ()

    // 元の wspace 相当（スペースとタブのみ + コメントをスキップ）
    let wspace = skipMany (choice [ anyOf [' '; '\t'] >>% (); blockComment; lineComment; metaLine ])

    // 改行を含む空白（spaces）と、その1回以上版（spaces1）をコメント対応で上書き
    let spaces = skipMany (choice [ whitespaceChar; blockComment; lineComment; metaLine ])
    let spaces1 = many1 (choice [ whitespaceChar; blockComment; lineComment; metaLine ]) >>% ()

    // 整数値リテラルパーサ
    let parseIntLiteral : Parser<Expression, unit> = 
        pint32 |>> Value.IntVal |>> Expression.ValueLit

    // float リテラルパーサ
    let parseFloatLiteral : Parser<Expression, unit> =
        pfloat |>> Value.FloatVal |>> Expression.ValueLit

    // 数値型リテラルパーサ(float or int)
    let parseNumLiteral : Parser<Expression, unit> =
        let parseOptions = 
            NumberLiteralOptions.AllowFraction ||| NumberLiteralOptions.AllowExponent ||| 
            NumberLiteralOptions.AllowPlusSign ||| NumberLiteralOptions.AllowMinusSign

        numberLiteral parseOptions "number"
        |>> fun numLit ->  
                if numLit.String.Contains(".") then
                    Value.FloatVal(float numLit.String)
                else
                    Value.IntVal(int numLit.String)
        |>> Expression.ValueLit

    // string リテラルパーサ
    let parseStringLiteral : Parser<Expression, unit> =
        between (pstring "\"") (pstring "\"") (manyChars (noneOf "\""))
        |>> Value.StringVal |>> Expression.ValueLit

    // アンダースコアかどうかを判定
    let isUnderScore c = if c = '_' then true else false

    // アンダースコアかアスキーか判定
    let isAsciiOrUnderSc c = isAsciiLetter c || isUnderScore c

    // char に対して文字か数字かを判定
    let isAsciiOrDigit c = isAsciiLetter c || isDigit c

    // アスキーか数字かアンダースコアか判定
    let isAsciiOrDigitOrUnderSc c = isAsciiOrDigit c || isUnderScore c

    // 変数名パーサ
    let parseIdentText : Parser<string, unit> =
        many1Satisfy2 isAsciiOrUnderSc isAsciiOrDigitOrUnderSc

    // 変数パーサ
    let parseVarible : Parser<Expression, unit> = parseIdentText |>> Expression.Var

    // bool リテラルパーサ
    let parseBoolLiteral : Parser<Expression, unit> =
        (stringReturn "true" true <|> stringReturn "false" false)
        |>> Value.BoolVal |>> Expression.ValueLit
        .>> notFollowedBy (many1Satisfy isAsciiOrDigitOrUnderSc)

    // 優先順位付き演算パーサの初期化
    let operPrecParser = OperatorPrecedenceParser<Expression, unit, unit>()
    let parseExpression = operPrecParser.ExpressionParser

    // 配列リテラルのパーサ
    let parseArrayLit : Parser<Expression, unit> =
        between (pstring "[" .>> wspace) (pstring "]" .>> wspace) (sepBy (parseExpression .>> wspace) (pstring "," .>> wspace))
        |>> Expression.ArrayLit

    // 引数リストのパーサ
    let parseArgs : Parser<Expression list, unit> =
        sepBy (parseExpression .>> spaces) (pstring "," .>> spaces)

    // 関数呼び出しパーサ
    let parseCallF : Parser<Expression, unit> =
        parseIdentText .>> spaces .>>. (between (pstring "(" .>> spaces) (pstring ")" .>> spaces) parseArgs)
        |>> fun (funcName, args) -> Expression.CallF(funcName, args)

    // インデックスアクセスパーサ
    let parseIndexSuffix =
        between (pstring "[" .>> wspace) (pstring "]" .>> wspace) parseExpression

    // かっこでくくられた式 or リテラル or 変数 のパース
    let parseTerm = choice [
        attempt parseNumLiteral
        attempt parseStringLiteral
        attempt parseBoolLiteral
        attempt parseArrayLit
        attempt parseCallF
        parseVarible
        between (pstring "(" .>> wspace) (pstring ")" .>> wspace) parseExpression
    ]

    operPrecParser.TermParser 
        <- parseTerm .>> wspace .>>. many parseIndexSuffix
        |>> fun (term, suff) ->
                List.fold (fun arr index -> Expression.AccessArrIndex(arr, index)) term suff


    // 算術，比較演算子の登録
    operPrecParser.AddOperator(InfixOperator("||", wspace, 1, Associativity.Left, fun l r -> Binary(l, LogOr, r)))
    operPrecParser.AddOperator(InfixOperator("&&", wspace, 2, Associativity.Left, fun l r -> Binary(l, LogAnd, r)))
    operPrecParser.AddOperator(InfixOperator("<",  wspace, 3, Associativity.None, fun l r -> Binary(l, LessThan, r)))
    operPrecParser.AddOperator(InfixOperator(">",  wspace, 3, Associativity.None, fun l r -> Binary(l, GreaterThan, r)))
    operPrecParser.AddOperator(InfixOperator("==", wspace, 3, Associativity.None, fun l r -> Binary(l, EqualTo, r)))
    operPrecParser.AddOperator(InfixOperator("+", wspace, 4, Associativity.Left, fun l r -> Binary(l, Add, r)))
    operPrecParser.AddOperator(InfixOperator("-", wspace, 4, Associativity.Left, fun l r -> Binary(l, Sub, r)))
    operPrecParser.AddOperator(InfixOperator("*", wspace, 5, Associativity.Left, fun l r -> Binary(l, Mul, r)))
    operPrecParser.AddOperator(InfixOperator("/", wspace, 5, Associativity.Left, fun l r -> Binary(l, Div, r)))
    operPrecParser.AddOperator(InfixOperator("**", wspace, 6, Associativity.Left, fun l r -> Binary(l, Pow, r)))
    
    // 末尾セミコロンパーサ
    let parseSemicolon : Parser<unit, unit> = spaces .>> pstring ";"

    // let 文のパーサ
    let parseLet : Parser<Statement, unit> =
        pstring "let" >>. spaces1 >>. parseIdentText .>> wspace .>> pstring "=" .>> wspace .>>. parseExpression 
        .>> parseSemicolon
        |>> fun (varName, expr) -> Statement.Let(varName, expr, Mutability.Immutable)

    // mut 文のパーサ
    let parseMut : Parser<Statement, unit> =
        pstring "mut" >>. spaces1 >>. parseIdentText .>> wspace .>> pstring "=" .>> wspace .>>. parseExpression
        .>> parseSemicolon
        |>> fun (varName, expr) -> Statement.Let(varName, expr, Mutability.Mutable)

    // 再代入 <- のパーサ
    let parseAssign : Parser<Statement, unit> =
        parseIdentText .>> wspace .>> pstring "<-" .>> wspace .>>. parseExpression
        .>> parseSemicolon
        |>> fun (varName, expr) -> Statement.Assign(varName, expr)

    // inspect 文のパーサ
    let parsePrint : Parser<Statement, unit> =
        pstring "inspect" >>. wspace >>. parseExpression
        .>> parseSemicolon
        |>> fun expr -> Statement.Inspect(expr)

    // return 文パーサ
    let parseReturn : Parser<Statement, unit> =
        pstring "return" >>. spaces1 >>. parseExpression .>> parseSemicolon
        |>> Statement.Return

    // exit 文パーサ
    let parseExit : Parser<Statement, unit> =
        pstring "exit" >>. parseSemicolon
        |>> fun _ -> Statement.Exit

    // 改行・空白行パーサ
    let parseLineEnd : Parser<unit, unit> =
        skipMany (anyOf ['\r'; '\n'])

    let parseStatement, parseStatementRef = createParserForwardedToRef<Statement, unit>()

    // 波括弧ブロックのパーサ
    let parseBlock: Parser<Statement, unit> =
        let blockContent = spaces >>. many (parseStatement .>> spaces)
        between (pstring "{" .>> spaces) (pstring "}" .>> spaces) blockContent
        |>> Statement.Block

    // if 文パーサ
    let parseIf: Parser<Statement, unit> =
        let parseCondition = between (pstring "(" .>> spaces) (pstring ")" .>> spaces) parseExpression
        let elifBranch = pstring "elif" >>. spaces >>. parseCondition .>>. parseBlock
        let elseBranch = opt (pstring "else" >>. spaces >>. parseBlock)

        tuple4
            (pstring "if" >>. spaces >>. parseCondition)
            parseBlock
            (many elifBranch)
            elseBranch
        |>> fun (condition, thenStatement, elifBranches, elseStatement) ->
            let continuation =
                List.foldBack
                    (fun (elifCondition, elifStatement) nextBranch ->
                        Some (Statement.If (elifCondition, elifStatement, nextBranch)))
                    elifBranches
                    elseStatement
            Statement.If (condition, thenStatement, continuation)

    // while 文パーサ
    let parseWhile: Parser<Statement, unit> =
        let parseCondition = between (pstring "(" .>> spaces) (pstring ")" .>> spaces) parseExpression

        tuple2
            (pstring "while" >>. spaces >>. parseCondition)
            parseBlock
        |>> fun (condition, stmts) -> Statement.While (condition, stmts)
        
    // 引数リストのパーサ (関数定義)
    let parseParams : Parser<string list, unit> =
        sepBy (parseIdentText .>> spaces) (pstring "," .>> spaces)
    
    // 関数定義文パーサ
    let parseFunction : Parser<Statement, unit> =
        let fHead = pstring "fun" >>. spaces1 >>. parseIdentText .>> spaces
        let fParams = between (pstring "(" .>> spaces) (pstring ")" .>> spaces) parseParams

        tuple3 fHead fParams (spaces >>. parseBlock)
        |>> fun (funcName, paramsList, stmts) -> Statement.Function (funcName, paramsList, stmts)

    // 返り値代入なし関数呼び出し文パーサ
    let parseCallFNotReturn : Parser<Statement, unit> =
        parseIdentText .>> spaces .>>. (between (pstring "(" .>> spaces) (pstring ")" .>> spaces) parseArgs) .>> parseSemicolon
        |>> fun (funcName, args) -> Statement.CallFNotReturn(funcName, args)

    // すべての文を統合するパーサ
    parseStatementRef.Value <-
        choice [
            attempt parseFunction
            attempt parseReturn
            attempt parseExit
            attempt parseLet
            attempt parseMut
            attempt parseAssign
            attempt parsePrint
            attempt parseIf
            attempt parseWhile
            attempt parseBlock
            attempt parseCallFNotReturn
        ]

    // プログラム全体のパーサ
    let parseProgram : Parser<Statement list, unit> =
        spaces >>. sepEndBy parseStatement spaces .>> eof
