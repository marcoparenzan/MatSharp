using MatSharpLib.Lexing;
using MatSharpLib.Runtime;

namespace MatSharpLib.Tests;

public class LexerTests
{
    static string Kinds(string src) => string.Join(" ", Lexer.Tokenize(src).Where(t => t.Kind != TK.Newline && t.Kind != TK.Eof).Select(t => t.Kind == TK.Op ? t.Text : t.Kind + ":" + t.Text));

    [Fact]
    public void SpaceSeparatesMatrixElements()
    {
        Assert.Equal("[ Num:1 , Num:2 , Num:3 ]", Kinds("[1 2 3]"));
        Assert.Equal("[ Num:1 , - Num:2 ]", Kinds("[1 -2]"));
        Assert.Equal("[ Num:1 - Num:2 ]", Kinds("[1 - 2]"));
        Assert.Equal("[ Ident:a , Ident:b ]", Kinds("[a b]"));
        Assert.Equal("[ Ident:a ' , Ident:b ' ]", Kinds("[a' b']"));
    }

    [Fact]
    public void ApostropheIsTransposeAfterValueAndStringOtherwise()
    {
        Assert.Equal("Ident:x ' ", Kinds("x'") + " ");
        Assert.Equal("Ident:x = Str:it's", Kinds("x = 'it''s'"));
        Assert.Equal("[ Str:a , Str:b ]", Kinds("['a' 'b']"));
        Assert.Equal("( Ident:a ) '", Kinds("(a)'"));
    }

    [Fact]
    public void EndInsideIndexIsLastElement()
    {
        Assert.Contains("EndIdx:end", Kinds("x(end)"));
        Assert.Contains("Keyword:end", Kinds("if x, y, end"));
        Assert.Contains("EndIdx:end", Kinds("c{end}"));
    }

    [Fact]
    public void CommentsAndContinuations()
    {
        Assert.Equal("Ident:a = Num:1", Kinds("a = 1 % comment"));
        Assert.Equal("Ident:a = Num:1 + Num:2", Kinds("a = 1 + ...\n 2"));
        Assert.Equal("Ident:a = Num:1", Kinds("%{\nblock\n%}\na = 1"));
    }

    [Fact]
    public void NumbersWithDotOperators()
    {
        Assert.Equal("Num:1 .* Ident:x", Kinds("1.*x"));
        Assert.Equal("Num:1.5 + Num:.5", Kinds("1.5+.5"));
        Assert.Equal("Num:1e3", Kinds("1e3"));
    }

    [Fact]
    public void CommandSyntax()
    {
        var toks = Lexer.Tokenize("hold on\nformat long");
        Assert.Equal(TK.Command, toks[0].Kind);
        Assert.Equal(new[] { "on" }, toks[0].Args);
    }
}

public class SemanticsTests
{
    [Theory]
    [InlineData("1+2*3", "7")]
    [InlineData("2^3^2", "64")]
    [InlineData("-2^2", "-4")]
    [InlineData("2^-1", "0.5")]
    [InlineData("[1 2 3]*2", "[2 4 6]")]
    [InlineData("[1 2 3]+[10;20]", "[11 12 13;21 22 23]")]
    [InlineData("[1 2;3 4]*[5;6]", "[17;39]")]
    [InlineData("[1 2;3 4]'", "[1 3;2 4]")]
    [InlineData("[1 2 3]'", "[1;2;3]")]
    [InlineData("1:5", "[1 2 3 4 5]")]
    [InlineData("10:-3:0", "[10 7 4 1]")]
    [InlineData("0:0.25:1", "[0 0.25 0.5 0.75 1]")]
    [InlineData("[1 2 3] == [1 5 3]", "[true false true]")]
    [InlineData("~[1 0 2]", "[false true false]")]
    [InlineData("mod(-7, 3)", "2")]
    [InlineData("rem(-7, 3)", "-1")]
    [InlineData("[3 1 2] > 1 & [1 1 0]", "[true false false]")]
    [InlineData("1/0", "Inf")]
    [InlineData("0/0", "NaN")]
    public void Arithmetic(string expr, string expected) => Assert.Equal(expected, T.M(expr));

    [Theory]
    [InlineData("A(2,3)", "6")]
    [InlineData("A(end,end)", "6")]
    [InlineData("A(:,2)", "[2;5]")]
    [InlineData("A(2,:)", "[4 5 6]")]
    [InlineData("A(:)'", "[1 4 2 5 3 6]")]
    [InlineData("A(5)", "3")]
    [InlineData("A(A>3)'", "[4 5 6]")]
    [InlineData("A([1 2],[1 3])", "[1 3;4 6]")]
    [InlineData("A(end:-1:1, 1)'", "[4 1]")]
    [InlineData("A(:, end+1-(1:2))", "[3 2;6 5]")]
    public void Indexing(string expr, string expected) => Assert.Equal(expected, T.M(expr, "A = [1 2 3; 4 5 6];"));

    [Theory]
    [InlineData("x = 1:5; x(2) = 20;", "x", "[1 20 3 4 5]")]
    [InlineData("x = []; x(3) = 7;", "x", "[0 0 7]")]
    [InlineData("x = 1:5; x(end+1) = 6;", "x", "[1 2 3 4 5 6]")]
    [InlineData("x = 1:5; x([1 3]) = [];", "x", "[2 4 5]")]
    [InlineData("A = eye(2); A(2,3) = 5;", "A", "[1 0 0;0 1 5]")]
    [InlineData("A = magic(3); A(:,2) = [];", "A", "[8 6;3 7;4 2]")]
    [InlineData("A = zeros(2); A(:) = 1:4;", "A", "[1 3;2 4]")]
    [InlineData("x = 1:6; x(x>3) = 0;", "x", "[1 2 3 0 0 0]")]
    [InlineData("x = zeros(1,3); x(:) = 5;", "x", "[5 5 5]")]
    [InlineData("A = []; A(:,1) = [1;2;3];", "A", "[1;2;3]")]
    [InlineData("A = zeros(2,2); A(1,:) = [7 8];", "A", "[7 8;0 0]")]
    public void Assignment(string setup, string var, string expected) => Assert.Equal(expected, T.M(var, setup));

    [Fact]
    public void ValueSemanticsCopyOnWrite()
    {
        Assert.Equal("[1 2 3]", T.M("a", "a = [1 2 3]; b = a; b(1) = 99;"));
        Assert.Equal("[99 2 3]", T.M("b", "a = [1 2 3]; b = a; b(1) = 99;"));
        Assert.Equal("[1 2 3]", T.M("a", "a = [1 2 3]; f = @(v) v; c = {a}; c{1}(2) = 0;"));
        Assert.Equal("1", T.M("s.x", "s.x = 1; t = s; t.x = 2;"));
        Assert.Equal("[1 2 3]", T.M("a", "function r = f(v), v(1) = 100; r = v; end\n a = [1 2 3]; f(a);"));
    }

    [Fact]
    public void ControlFlow()
    {
        Assert.Equal(55, T.N("s", "s = 0; for k = 1:10, s = s + k; end"));
        Assert.Equal(5, T.N("n", "n = 0; while true, n = n + 1; if n >= 5, break; end, end"));
        Assert.Equal(25, T.N("s", "s = 0; for k = 1:10, if mod(k,2) == 0, continue; end, s = s + k; end"));
        Assert.Equal(3, T.N("r", "x = 'b'; switch x, case 'a', r = 1; case {'b','c'}, r = 3; otherwise, r = 0; end"));
        Assert.Equal(2, T.N("r", "x = 7; switch x, case 1, r = 1; case 7, r = 2; end"));
        Assert.Equal(15, T.N("s", "s = 0; for v = [1 2 3; 4 5 6], s = s + v(2); end"));
        Assert.Equal(10, T.N("n", "n = 0; do n = n + 5; until n >= 10"));
        Assert.Equal(3, T.N("r", "if [] , r = 1; elseif [1 1 1], r = 3; else r = 2; end"));
    }

    [Fact]
    public void FunctionsAndClosures()
    {
        Assert.Equal(120, T.N("f(5)", "function r = f(n), if n <= 1, r = 1; else r = n * f(n-1); end, end"));
        Assert.Equal("[7 12]", T.M("[a b]", "function [s, d] = g(x, y), s = x + y; d = x * y; end\n [a, b] = g(3, 4);"));
        Assert.Equal(6, T.N("f(1,2,3)", "function r = f(varargin), r = sum([varargin{:}]); end"));
        Assert.Equal(2, T.N("f(1,2)", "function r = f(a, b), r = nargin; end"));
        Assert.Equal(7, T.N("h(3)", "k = 4; h = @(x) x + k;"));
        Assert.Equal(7, T.N("h(3)", "k = 4; h = @(x) x + k; k = 100;"));
        Assert.Equal(9, T.N("g(3)", "sq = @(x) x.^2; g = @(x) sq(x);"));
        Assert.Equal("[1 4 9]", T.M("arrayfun(@(x) x^2, 1:3)"));
    }

    [Fact]
    public void MultipleReturnValues()
    {
        Assert.Equal("2", T.M("i", "[m, i] = max([2 9 4 1]);"));
        Assert.Equal(2, T.N("r", "[~, r] = max([1 5 2]);"));
        Assert.Equal("[3 1]", T.M("size(zeros(3,1))"));
        Assert.Equal(1, T.N("c", "[r, c] = size(zeros(3,1));"));
        Assert.Equal(12, T.N("a*b", "[a, b] = deal(3, 4);"));
    }

    [Fact]
    public void CellsAndStructs()
    {
        Assert.Equal("2", T.M("numel(c)", "c = {1, 'two'};"));
        Assert.Equal("1", T.M("c{1}", "c = {1, 'two'};"));
        Assert.Equal("\"two\"", T.M("c{2}", "c = {1, 'two'};"));
        Assert.Equal("[1 2 3]", T.M("[c{:}]", "c = {1, 2, 3};"));
        Assert.Equal("5", T.M("c{3}", "c = {}; c{3} = 5;"));
        Assert.Equal("3", T.M("s.a.b", "s.a.b = 3;"));
        Assert.Equal("[1 2]", T.M("[s.v]", "s(1).v = 1; s(2).v = 2;"));
        Assert.Equal("2", T.M("numel(s)", "s(1).v = 1; s(2).v = 2;"));
        Assert.Equal("true", T.M("isfield(s, 'x')", "s.x = 1;"));
        Assert.Equal("false", T.M("isfield(s, 'y')", "s.x = 1;"));
        Assert.Equal("\"a,b\"", T.M("strjoin(fieldnames(s)', ',')", "s.a = 1; s.b = 2;"));
        Assert.Equal("7", T.M("s.(f)", "s.abc = 7; f = 'abc';"));
        Assert.Equal("[1 4 9]", T.M("cellfun(@(x) x^2, {1,2,3})"));
        Assert.Equal("2", T.M("numel(cellfun(@(x) x*2, {1,2}, 'UniformOutput', false))"));
        Assert.Equal("[2 3]", T.M("cellfun(@numel, {'ab','xyz'})"));
        Assert.Equal("[1 2;3 4]", T.M("cell2mat({[1 2];[3 4]})"));
    }

    [Fact]
    public void Strings()
    {
        Assert.Equal("\"abcdef\"", T.M("['abc' 'def']"));
        Assert.Equal("\"HELLO\"", T.M("upper('hello')"));
        Assert.Equal("true", T.M("strcmp('a', 'a')"));
        Assert.Equal("\"a-b\"", T.M("strjoin({'a','b'}, '-')"));
        Assert.Equal("2", T.M("numel(strsplit('a,b', ','))"));
        Assert.Equal("\"x42y\"", T.M("sprintf('x%dy', 42)"));
        Assert.Equal("\"3.14\"", T.M("sprintf('%.2f', pi)"));
        Assert.Equal("\"1 2 3 \"", T.M("sprintf('%d ', [1 2 3])"));
        Assert.Equal("\"1.5\"", T.M("sprintf('%d', 1.5)"));
        Assert.Equal("\"abc\"", T.M("strtrim('  abc  ')"));
        Assert.Equal("\"3.1416\"", T.M("num2str(pi)"));
        Assert.Equal("\"42\"", T.M("num2str(42)"));
        Assert.Equal("\"1  2  3\"", T.M("num2str([1 2 3])"));
        Assert.Equal("3.5", T.M("str2double('3.5')"));
        Assert.Equal("NaN", T.M("str2double('abc')"));
        Assert.Equal("3", T.M("strfind('abcabc', 'ca')"));
        Assert.Equal("[1 4]", T.M("strfind('abcabc', 'abc')"));
        Assert.Equal("\"b\"", T.M("regexprep('abc', 'a(.)c', '$1')"));
        Assert.Equal("\"7\"", T.M("regexp('ab7', '\\d', 'match', 'once')"));
        Assert.Equal("\"100000\"", T.M("sprintf('%g', 100000)"));
        Assert.Equal("\"1e+06\"", T.M("sprintf('%g', 1000000)"));
        Assert.Equal("\"0.0001\"", T.M("sprintf('%g', 0.0001)"));
        Assert.Equal("\"1e-05\"", T.M("sprintf('%g', 0.00001)"));
    }

    [Fact]
    public void IntegerAndLogicalClasses()
    {
        Assert.Equal("127", T.M("int8(200)"));
        Assert.Equal("-128", T.M("int8(-200)"));
        Assert.Equal("3", T.M("int32(5) / int32(2)"));
        Assert.Equal("\"int32\"", T.M("class(int32(5) + 1)"));
        Assert.Equal("\"double\"", T.M("class(true + true)"));
        Assert.Equal("255", T.M("uint8(300)"));
        Assert.Equal("\"logical\"", T.M("class(1 > 0)"));
        Assert.Equal("\"char\"", T.M("class('a')"));
        Assert.Equal("97", T.M("double('a')"));
        Assert.Equal("\"A\"", T.M("char(65)"));
    }

    [Fact]
    public void ComplexNumbers()
    {
        Assert.Equal("5", T.M("abs(3+4i)"));
        Assert.Equal("-1", T.M("i*i"));
        Assert.Equal("3+4i", T.M("3+4i"));
        Assert.Equal("3-4i", T.M("conj(3+4i)"));
        Assert.Equal("0+1i", T.M("sqrt(-1)"));
        Assert.Equal("[2 3]", T.M("[real(2+3i) imag(2+3i)]"));
    }

    [Fact]
    public void ReductionsAndSearch()
    {
        Assert.Equal("[5 7 9]", T.M("sum([1 2 3;4 5 6])"));
        Assert.Equal("[6;15]", T.M("sum([1 2 3;4 5 6], 2)"));
        Assert.Equal("21", T.M("sum(sum([1 2 3;4 5 6]))"));
        Assert.Equal("[2.5 3.5 4.5]", T.M("mean([1 2 3;4 5 6])"));
        Assert.Equal("[1 3 6]", T.M("cumsum([1 2 3])"));
        Assert.Equal("[4 6]", T.M("max([1 6; 4 2])"));
        Assert.Equal("[true false false]", T.M("[5 1 3] == max([5 1 3])"));
        Assert.Equal("[1 4 9]", T.M("sort([9 1 4])"));
        Assert.Equal("[9 4 1]", T.M("sort([9 1 4], 'descend')"));
        Assert.Equal("[2 4]", T.M("find([0 1 0 1])"));
        Assert.Equal("[1 2 3]", T.M("unique([3 1 2 3 1])"));
        Assert.Equal("true", T.M("any([0 0 1])"));
        Assert.Equal("false", T.M("all([1 0 1])"));
        Assert.Equal("[true false]", T.M("ismember([2 5], [1 2 3])"));
        Assert.Equal("[2 3]", T.M("diff([1 3 6])"));
        Assert.Equal("1.58113883008419", T.M("std([1 2 3 4 5])"));
        Assert.Equal("5", T.M("norm([3 4])"));
        Assert.Equal(1, T.N("abs(det([1 2;3 4]) + 2) < 1e-12"));
        Assert.Equal(1, T.N("norm(([1 2;3 4] \\ [0;-2]) - [-2;1]) < 1e-12"));
        Assert.Equal(1, T.N("norm(inv([1 2;3 4]) * [1 2;3 4] - eye(2)) < 1e-12"));
    }

    [Fact]
    public void ErrorsAreCatchable()
    {
        Assert.Equal("\"boom\"", T.M("msg", "try, error('boom'); catch e, msg = e.message; end"));
        Assert.Equal("\"My:id\"", T.M("e.identifier", "try, error('My:id', 'x %d', 3); catch e, end"));
        Assert.Equal("\"x 3\"", T.M("e.message", "try, error('My:id', 'x %d', 3); catch e, end"));
        Assert.Contains("Undefined function or variable", T.Fails("undefined_thing + 1").Message);
        Assert.Contains("incompatible sizes", T.Fails("[1 2 3] + [1 2]").Message);
        Assert.Contains("Index exceeds", T.Fails("x = [1 2 3]; x(5)").Message);
        Assert.Equal(2, T.N("n", "n = 0; try, error('a'); catch, n = 1; end; try, x = zeros(2); x(7); catch, n = n + 1; end"));
    }

    [Fact]
    public void DisplayFormats()
    {
        Assert.Equal("x = 5\n", T.Out("x = 5"));
        Assert.Equal("x = 3.1416\n", T.Out("x = pi"));
        Assert.Equal("x = 'hi'\n", T.Out("x = 'hi'"));
        Assert.Equal("", T.Out("x = 5;"));
        Assert.Equal("ans = 3\n", T.Out("1+2"));
        Assert.Equal("x =\n\n     1     2     3\n\n", T.Out("x = [1 2 3]"));
        Assert.Equal("x =\n\n    0.5000    1.5000\n\n", T.Out("x = [0.5 1.5]"));
        Assert.Equal("x =\n\n     []\n\n", T.Out("x = []"));
        Assert.Equal("x = 1.0000 + 2.0000i\n", T.Out("x = 1 + 2i"));
        Assert.Equal("5\n", T.Out("disp(5)"));
        Assert.Equal("hello\n", T.Out("disp('hello')"));
        Assert.Equal("a = 1\nb = 2\n", T.Out("a = 1, b = 2"));
        Assert.Equal("x = 1.2346e+03\n", T.Out("x = 1234.5678"));
        Assert.Equal("x = 1\n", T.Out("x = true"));
    }

    [Fact]
    public void GlobalAndPersistent()
    {
        Assert.Equal(3, T.N("r", "function counter(), persistent n; if isempty(n), n = 0; end, n = n + 1; global G; G = n; end\n global G; counter(); counter(); counter(); r = G;"));
    }

    [Fact]
    public void EvalAndFeval()
    {
        Assert.Equal(12, T.N("x", "eval('x = 3 * 4;');"));
        Assert.Equal(9, T.N("feval(@(a) a^2, 3)"));
        Assert.Equal(4, T.N("feval('sqrt', 16)"));
        Assert.Equal("@(x)x+1", ((Mat)new MatEngine().Eval("func2str(@(x) x + 1)")).AsString());
    }

    [Fact]
    public void ParseErrorsAreReported()
    {
        Assert.Throws<MatSyntaxError>(() => new MatEngine().Run("if x"));
        Assert.Throws<MatSyntaxError>(() => new MatEngine().Run("x = [1 2"));
        Assert.Throws<MatSyntaxError>(() => new MatEngine().Run("x = 'abc"));
    }

    [Fact]
    public void ShapeFunctions()
    {
        Assert.Equal("[2 3]", T.M("size(zeros(2,3))"));
        Assert.Equal("[1 4;2 5;3 6]", T.M("reshape(1:6, 3, 2)"));
        Assert.Equal("[1 2 1 2;1 2 1 2]", T.M("repmat([1 2], 2, 2)"));
        Assert.Equal("[1 2;3 4;5 6]", T.M("[[1 2]; [3 4]; [5 6]]"));
        Assert.Equal("[3 2 1]", T.M("fliplr(1:3)"));
        Assert.Equal("[1 0;0 1]", T.M("eye(2)"));
        Assert.Equal("[0 0 0]", T.M("zeros(1,3)"));
        Assert.Equal("[1 1;1 1]", T.M("ones(2)"));
        Assert.Equal("[0 0.5 1]", T.M("linspace(0,1,3)"));
        Assert.Equal("[8 1 6;3 5 7;4 9 2]", T.M("magic(3)"));
        Assert.Equal("[1 2 3;1 2 3]", T.M("meshgrid(1:3, 1:2)"));
        Assert.Equal("3", T.M("sub2ind([2 3], 1, 2)"));
        Assert.Equal("[3 4 1 2]", T.M("circshift(1:4, 2)"));
    }
}


