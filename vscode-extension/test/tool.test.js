// Run with: npm test   (compiles first; uses node's built-in test runner, no extra packages)
const test = require("node:test");
const assert = require("node:assert/strict");
const { runArgs, figuresArgs, parseVersion, figureFiles, dedent, isBlank, isMatlabLike } = require("../out/tool.js");

test("runArgs passes the file as one argument, even with spaces", () => {
    assert.deepEqual(runArgs("C:\\My Scripts\\a b.m"), ["run", "C:\\My Scripts\\a b.m"]);
});

test("runArgs rejects an empty file name", () => {
    assert.throws(() => runArgs(""), /file name/);
});

test("figuresArgs puts --figures before the run command", () => {
    assert.deepEqual(figuresArgs("x.m", "C:\\Temp\\figs"), ["--figures", "C:\\Temp\\figs", "run", "x.m"]);
    assert.throws(() => figuresArgs("x.m", ""), /figures folder/);
});

test("parseVersion reads release and preview versions", () => {
    assert.equal(parseVersion("0.1.1-net11-preview.4\n"), "0.1.1-net11-preview.4");
    assert.equal(parseVersion("MatSharp 0.1.0"), "0.1.0");
    assert.equal(parseVersion("MatSharp — MATLAB/Octave interpreter for .NET\n  matsharp run <file.m>"), undefined);
});

test("figureFiles keeps only figure PNGs and orders them numerically", () => {
    assert.deepEqual(
        figureFiles(["figure10.png", "notes.txt", "figure2.png", "figure1.png", "figure3.jpg", "Figure4.PNG"]),
        ["figure1.png", "figure2.png", "Figure4.PNG", "figure10.png"]);
    assert.deepEqual(figureFiles([]), []);
});

test("dedent removes common indentation and keeps relative indentation", () => {
    assert.equal(dedent("    if x\n        y = 1;\n    end"), "if x\n    y = 1;\nend\n");
    assert.equal(dedent("  a = 1;\r\n\r\n  b = 2;\r\n"), "a = 1;\n\nb = 2;\n");
});

test("isBlank", () => {
    assert.equal(isBlank(" \n\t "), true);
    assert.equal(isBlank("x = 1;"), false);
});

test("isMatlabLike recognises .m files and MATLAB-like languages", () => {
    assert.equal(isMatlabLike("C:\\a\\solve.m", "objective-c"), true);
    assert.equal(isMatlabLike("solve.MSHARP", "plaintext"), true);
    assert.equal(isMatlabLike("untitled-1", "matlab"), true);
    assert.equal(isMatlabLike("script.py", "python"), false);
    assert.equal(isMatlabLike("model.mat", "plaintext"), false);
});
