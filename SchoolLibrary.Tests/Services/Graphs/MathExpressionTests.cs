using SchoolLibrary.Services.Markdown.Graphs;

namespace SchoolLibrary.Tests.Services.Graphs;

public class MathExpressionTests
{
    [Theory]
    [InlineData("x", 3, 3)]
    [InlineData("2x + 1", 3, 7)]
    [InlineData("x^2 - 4", 3, 5)]
    [InlineData("-x^2", 3, -9)]
    [InlineData("2^3^2", 0, 512)]
    [InlineData("2^-1", 0, 0.5)]
    [InlineData("3(x + 1)", 2, 9)]
    [InlineData("(x + 1)(x - 1)", 3, 8)]
    [InlineData("x²", 4, 16)]
    [InlineData("x³", 2, 8)]
    [InlineData("2,5x", 2, 5)]
    [InlineData("0.5 * x", 4, 2)]
    [InlineData("|x - 5|", 2, 3)]
    [InlineData("|x| - |x - 4|", 1, -2)]
    [InlineData("2|x|", -3, 6)]
    [InlineData("√x", 9, 3)]
    [InlineData("√(x + 7)", 9, 4)]
    [InlineData("sqrt(x)", 16, 4)]
    [InlineData("abs(x)", -2, 2)]
    [InlineData("x : 2", 8, 4)]
    [InlineData("x − 1", 3, 2)]
    [InlineData("6 / 2x", 2, 6)]
    [InlineData("2X", 2, 4)]
    [InlineData("log(x)", 1000, 3)]
    [InlineData("log2(x)", 8, 3)]
    [InlineData("ln(e^x)", 2, 2)]
    [InlineData("exp(0)", 5, 1)]
    [InlineData("floor(x)", 2.7, 2)]
    [InlineData("round(x)", 2.5, 3)]
    [InlineData("sign(x)", -4, -1)]
    public void Evaluate_ComputesTheValue(string formula, double x, double expected)
    {
        Assert.Equal(expected, MathExpression.Parse(formula).Evaluate(x), 9);
    }

    [Theory]
    [InlineData("sin(x)")]
    [InlineData("2sin(x)")]
    [InlineData("x sin(x)")]
    [InlineData("tg(x)")]
    [InlineData("pi x")]
    [InlineData("πx")]
    [InlineData("xsin(x)")]
    [InlineData("2xx")]
    [InlineData("log2(x)")]
    public void Evaluate_KnowsFunctionsAndConstants(string formula)
    {
        var value = MathExpression.Parse(formula).Evaluate(1);

        Assert.True(double.IsFinite(value));
    }

    [Fact]
    public void Evaluate_TrigonometryIsInRadians()
    {
        Assert.Equal(1, MathExpression.Parse("sin(x)").Evaluate(Math.PI / 2), 9);
        Assert.Equal(Math.PI, MathExpression.Parse("2 pi").Evaluate(0) / 2, 9);
    }

    [Fact]
    public void Evaluate_SinSquared_IsTheSquareOfTheSine()
    {
        Assert.Equal(0.25, MathExpression.Parse("sin(x)^2").Evaluate(Math.PI / 6), 9);
    }

    [Theory]
    [InlineData("sqrt(x)", -1)]
    [InlineData("ln(x)", -1)]
    public void Evaluate_OutsideTheDomain_IsNaN(string formula, double x)
    {
        Assert.True(double.IsNaN(MathExpression.Parse(formula).Evaluate(x)));
    }

    [Fact]
    public void Evaluate_DivisionByZero_IsInfinite()
    {
        Assert.True(double.IsInfinity(MathExpression.Parse("1/x").Evaluate(0)));
    }

    [Theory]
    [InlineData("", "липсва формула")]
    [InlineData("2 + ", "свършва неочаквано")]
    [InlineData("(x + 1", "затваряща скоба")]
    [InlineData("x + 1)", "затваряща скоба без отваряща")]
    [InlineData("|x + 1", "черта на модула")]
    [InlineData("sinn(x)", "непознато име „sinn“")]
    [InlineData("2 + y", "непознато име „y“")]
    [InlineData("y + 1", "непознато име „y“")]
    [InlineData("sin x", "след sin трябва скоба")]
    [InlineData("x # 2", "непознат знак „#“")]
    [InlineData("2 * * x", "се очаква число")]
    public void Parse_InvalidFormula_ThrowsWithAReason(string formula, string reason)
    {
        var error = Assert.Throws<GraphException>(() => MathExpression.Parse(formula));

        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void Parse_TooLong_IsRefused()
    {
        var formula = string.Join("+", Enumerable.Repeat("x", 120));

        var error = Assert.Throws<GraphException>(() => MathExpression.Parse(formula));

        Assert.Contains("по-дълга", error.Message);
    }

    [Fact]
    public void Parse_TooDeep_IsRefused()
    {
        var formula = new string('(', 60) + "x" + new string(')', 60);

        var error = Assert.Throws<GraphException>(() => MathExpression.Parse(formula));

        Assert.Contains("вложена", error.Message);
    }

    [Fact]
    public void Text_IsTheFormulaAsWritten()
    {
        Assert.Equal("2x + 1", MathExpression.Parse("  2x + 1 ").Text);
    }
}
