using System.Collections.Generic;
using System.Linq;
using HVR.Vixxy;
using HVR.Vixxy.Editor;
using NUnit.Framework;

namespace HVR.Basis.Comms.Tests.Editor
{
    /// The text of a formula, and the steps it gives.
    public class VixxyAggregatorFormulaTests
    {
        private static readonly Dictionary<string, float> Values = new() { { "A", 2f }, { "B", 3f }, { "C", 5f }, { "D", 7f }, { "Neg", -4f }, { "FT/v2/JawOpen", 11f }, { "My value-1", 13f } };

        [TestCase("A", 2f)]
        [TestCase("A + B", 5f)]
        [TestCase("A - B", -1f)]
        [TestCase("A-B", -1f)]
        [TestCase("  A   -B ", -1f)]
        [TestCase("A\n - B", -1f)]
        [TestCase("A \u2212 B", -1f, TestName = "The minus sign of a phone keyboard")]
        [TestCase("A \u00D7 B", 6f, TestName = "The multiplication sign")]
        [TestCase("A * B", 6f)]
        [TestCase("A - B - C", -6f)]
        [TestCase("A - (B - C)", 4f)]
        [TestCase("A + B * C", 17f)]
        [TestCase("A * B + C", 11f)]
        [TestCase("A - B * C", -13f)]
        [TestCase("A * B - C * D", -29f)]
        [TestCase("(A - B) * (C - D)", 2f)]
        [TestCase("(A - B) * (C + D)", -12f)]
        [TestCase("(A + B) * C", 25f)]
        [TestCase("((A))", 2f)]
        [TestCase("((A + B) * (C - D)) - ((A - D) * (B + C))", 30f)]
        [TestCase("(A + B) - (C + D)", -7f)]
        [TestCase("-A", -2f)]
        [TestCase("--A", 2f)]
        [TestCase("+A", 2f)]
        [TestCase("-(A + B)", -5f)]
        [TestCase("A + -B", -1f)]
        [TestCase("A - -B", 5f)]
        [TestCase("A * -B", -6f)]
        [TestCase("A - -2", 4f)]
        [TestCase("|A - B|", 1f)]
        [TestCase("abs(A - B)", 1f)]
        [TestCase("ABS(Neg)", 4f)]
        [TestCase("|A| - |Neg|", -2f)]
        [TestCase("||Neg| - C|", 1f)]
        [TestCase("|A - |Neg - B||", 5f)]
        [TestCase("A * |Neg| * B", 24f)]
        [TestCase("0.5 * A", 1f)]
        [TestCase(".5 * A", 1f)]
        [TestCase("2 * 3 + A", 8f)]
        [TestCase("7", 7f)]
        [TestCase("-(2 - 5)", 3f)]
        [TestCase("|-2|", 2f)]
        [TestCase("remap(A, 0, 4, 0, 1)", 0.5f)]
        [TestCase("remap(A, 0, 1, 0, 10)", 20f)]
        [TestCase("remapClamped(A, 0, 1, 0, 10)", 10f)]
        [TestCase("REMAPCLAMPED(Neg, 0, 1, 0, 10)", 0f)]
        [TestCase("remap(A - B, -1, 1, 0, 2 * 5)", 0f)]
        [TestCase("remapClamped(|A - B|, 0, 1, 0, 100) - B", 97f)]
        [TestCase("A * remap(B, 0, 6, -1, 1)", 0f)]
        [TestCase("FT/v2/JawOpen - A", 9f)]
        [TestCase("\"My value-1\" - A", 11f)]
        [TestCase("\"A\" + A", 4f)]
        [TestCase("B / A", 1.5f)]
        [TestCase("ceil(B / A)", 2f)]
        [TestCase("floor(B / A)", 1f)]
        [TestCase("round(B / A)", 2f)]
        [TestCase("Round(-B / A)", -2f)]
        [TestCase("round(1.2) + CEIL(0.1)", 2f)]
        [TestCase("B /A", 1.5f)]
        [TestCase("B \u00F7 A", 1.5f, TestName = "The division sign")]
        [TestCase("(B)/(A)", 1.5f)]
        [TestCase("FT/v2/JawOpen / A", 5.5f)]
        [TestCase("A / FT/v2/JawOpen * FT/v2/JawOpen", 2f)]
        [TestCase("B / A / A", 0.75f)]
        [TestCase("B / (A / A)", 3f)]
        [TestCase("A * B / 4", 1.5f)]
        [TestCase("A + B / A", 3.5f)]
        [TestCase("(A + B) / (D - A)", 1f)]
        [TestCase("B / -A", -1.5f)]
        [TestCase("1/4", 0.25f)]
        [TestCase("1 / A", 0.5f)]
        [TestCase("A / 0", 0f)]
        [TestCase("5 / 0", 0f)]
        [TestCase("A / (B - B)", 0f)]
        [TestCase("(A - A) / (B - B)", 0f)]
        [TestCase("divide(B, A)", 1.5f)]
        [TestCase("divide(B, A, 5)", 1.5f)]
        [TestCase("divide(A, B - B, 5)", 5f)]
        [TestCase("Divide(A + B, 0, -5) + 1", -4f)]
        [TestCase("divide(3, 0, 5)", 5f)]
        [TestCase("cos(A - A) + Sin(0) + TAN(0)", 1f)]
        [TestCase("acos(1) + asin(0) + atan(0)", 0f)]
        [TestCase("acos(A)", 0f)]
        [TestCase("repeat(A + B, 4)", 1f)]
        [TestCase("Repeat(-A, B)", 1f)]
        [TestCase("repeat(7, A + B)", 2f)]
        [TestCase("repeat(-0.25, 1)", 0.75f)]
        [TestCase("acos(A, 5)", 5f)]
        [TestCase("asin(A, -5) * 2", -10f)]
        [TestCase("tan(A - A, 5) + tan(1.5708, 3)", 3f)]
        [TestCase("A < B", 1f)]
        [TestCase("A > B", 0f)]
        [TestCase("A>=B", 0f)]
        [TestCase("A <= 2", 1f)]
        [TestCase("A >= 2", 1f)]
        [TestCase("A < 2", 0f)]
        [TestCase("B \u2265 A", 1f, TestName = "The greater or equal sign")]
        [TestCase("B \u2264 A", 0f, TestName = "The less or equal sign")]
        [TestCase("A + B > C - 1", 1f)]
        [TestCase("(A < B) * 10", 10f)]
        [TestCase("A < B and B < C", 1f)]
        [TestCase("A < B AND B > C", 0f)]
        [TestCase("A and Neg", 1f, TestName = "Any value other than 0 counts as true")]
        [TestCase("A and 0", 0f)]
        [TestCase("A - A or 0", 0f)]
        [TestCase("A or 0", 1f)]
        [TestCase("A xor B", 0f)]
        [TestCase("A xor (B > C)", 1f)]
        [TestCase("not A", 0f)]
        [TestCase("not (A > B)", 1f)]
        [TestCase("not(A)", 0f)]
        [TestCase("not A > B", 1f, TestName = "The word not is about the comparison")]
        [TestCase("!A < B", 1f, TestName = "The symbol for not is only about the value")]
        [TestCase("!A > B", 0f)]
        [TestCase("not not A", 1f)]
        [TestCase("!!A + 1", 2f)]
        [TestCase("not -A", 0f)]
        [TestCase("not ||A| - 2|", 1f)]
        [TestCase("|not |A - 2||", 1f)]
        [TestCase("1 + not A", 1f)]
        [TestCase("A > B && B > C || C > B", 1f)]
        [TestCase("0 and 0 or 1", 1f)]
        [TestCase("1 or 0 and 0", 1f, TestName = "And comes before or")]
        [TestCase("1 or 1 xor 1", 1f, TestName = "Xor comes before or")]
        [TestCase("1 xor 1 and 0", 1f, TestName = "And comes before xor")]
        [TestCase("not 0 and 0", 0f, TestName = "Not comes before and")]
        [TestCase("|A| || |B|", 1f)]
        [TestCase("||Neg| - (A - A || A)|", 3f, TestName = "Bars inside brackets inside bars")]
        [TestCase("|not A| + |A > B|", 0f)]
        public void TheStepsCalculateTheFormula(string text, float expected)
        {
            var formula = VAggregatorFormula.Parse(text);
            Assert.IsNull(formula.Error);
            Assert.AreEqual(expected, Calculate(formula.Generate(name => name.text)), 1e-4f);
        }

        [Test]
        public void ASimpleFormula_GivesSimpleSteps()
        {
            AssertSteps("A - B", "Start A", "Subtract B");
            AssertSteps("|A - B| * 0.5", "Start A", "Subtract B", "Absolute", "Multiply 0.5");
            AssertSteps("A + B * C", "Start A", "Start B", "Multiply C", "Add line 1");
            AssertSteps("A + -B", "Start A", "Subtract B");
            AssertSteps("Curve(A - B) * 2", "Start A", "Subtract B", "Curve", "Multiply 2");
            AssertSteps("A / B", "Start A", "Divide B");
            AssertSteps("A/B", "Start A/B");
            AssertSteps("A >= B", "Start A", "GreaterOrEqual B");
            AssertSteps("not A and B > 0.5", "Start A", "Not", "Start B", "GreaterThan 0.5", "And line 2");
            AssertSteps("0.5 < A + B", "Start A", "Add B", "Start 0.5", "LessThan line 2");
            AssertSteps("A or B xor C", "Start A", "Start B", "Xor C", "Or line 1");
            AssertSteps("round(ceil(floor(A)))", "Start A", "Floor", "Ceil", "Round");
            AssertSteps("2 / A", "Start 2", "Divide A");
            AssertSteps("repeat(A * 2, B)", "Start A", "Multiply 2", "Repeat B");
            AssertSteps("repeat(A, B + C)", "Start B", "Add C", "Start A", "Repeat line 2");
            AssertSteps("A / (B + C)", "Start B", "Add C", "Start A", "Divide line 2");
        }

        [Test]
        public void TwoSides_UseTheResultOfAnEarlierLine()
        {
            AssertSteps("(A - B) * (C - D)", "Start A", "Subtract B", "Start C", "Subtract D", "Multiply line 2");
            AssertSteps("A - B * C", "Start B", "Multiply C", "Start A", "Subtract line 2");
        }

        [TestCase("", 0)]
        [TestCase("   ", 0)]
        [TestCase("A -", 3)]
        [TestCase("A - ", 4)]
        [TestCase("* A", 0)]
        [TestCase("A B", 2)]
        [TestCase("A (B)", 0, TestName = "An unknown function")]
        [TestCase("(A) (B)", 4)]
        [TestCase("(A - B", 0)]
        [TestCase("A - (B", 4)]
        [TestCase("A - B)", 5)]
        [TestCase("()", 1)]
        [TestCase("|A - B", 0)]
        [TestCase("||", 2)]
        [TestCase("A/ B", 1)]
        [TestCase("A / ", 4)]
        [TestCase("divide(A)", 8)]
        [TestCase("round(A, 1)", 7)]
        [TestCase("cos(A, 1)", 5)]
        [TestCase("repeat(A)", 8)]
        [TestCase("repeat(A, 1, 2)", 11)]
        [TestCase("repeat(A, 1", 0)]
        [TestCase("acos(A, B)", 8)]
        [TestCase("acos(A, 1, 2)", 9)]
        [TestCase("tan(A, 1", 0)]
        [TestCase("atan(A, 1)", 6)]
        [TestCase("divide(A, B, C)", 13)]
        [TestCase("divide(A, B, 1, 2)", 14)]
        [TestCase("divide(A, B", 0)]
        [TestCase("/B", 0)]
        [TestCase("0,5 * A", 1)]
        [TestCase("1.2.3", 0)]
        [TestCase("3D", 0)]
        [TestCase("\"A", 0)]
        [TestCase("A + \" \"", 4)]
        [TestCase("A & B", 2)]
        [TestCase("A % B", 2)]
        [TestCase("A | B", 2)]
        [TestCase("A = B", 2)]
        [TestCase("A > = B", 4)]
        [TestCase("> B", 0)]
        [TestCase("A >", 3)]
        [TestCase("A < B < C", 6)]
        [TestCase("A and", 5)]
        [TestCase("A andB", 2)]
        [TestCase("and A", 0)]
        [TestCase("A + or", 4)]
        [TestCase("A and or B", 6)]
        [TestCase("not", 3)]
        [TestCase("A B and", 2)]
        [TestCase("!", 1)]
        [TestCase("abs(A, B)", 5)]
        [TestCase("abs(A", 0)]
        [TestCase("abs()", 4)]
        [TestCase("curve(A, 1)", 7)]
        [TestCase("remap(A)", 7)]
        [TestCase("remap(A, 0, 1, 0)", 16)]
        [TestCase("remap(A, 0, 1, 0, 1, 2)", 19)]
        [TestCase("remap(A, B, 1, 0, 1)", 9)]
        [TestCase("unknown(A)", 0)]
        public void Mistakes_SayWhereTheyAre(string text, int position)
        {
            var formula = VAggregatorFormula.Parse(text);
            Assert.IsNotEmpty(formula.Error);
            Assert.AreEqual(position, formula.ErrorPosition, formula.Error);
        }

        [Test]
        public void Null_IsAnEmptyFormula() => Assert.IsNotNull(VAggregatorFormula.Parse(null).Error);

        [Test]
        public void VeryDeepFormulas_AreRefused_InsteadOfCrashing()
        {
            Assert.IsNotNull(VAggregatorFormula.Parse(new string('(', 100000) + "A").Error);
            Assert.IsNotNull(VAggregatorFormula.Parse(new string('-', 100000) + "A").Error);
            Assert.IsNotNull(VAggregatorFormula.Parse(new string('|', 100000) + "A").Error);
            Assert.IsNotNull(VAggregatorFormula.Parse(new string('!', 100000) + "A").Error);
            Assert.IsNotNull(VAggregatorFormula.Parse("A" + string.Concat(Enumerable.Repeat(" and A", 100000))).Error);
            Assert.IsNotNull(VAggregatorFormula.Parse("A" + string.Concat(Enumerable.Repeat(" + A", 100000))).Error);
            Assert.IsNull(VAggregatorFormula.Parse("A" + string.Concat(Enumerable.Repeat(" + A", 200))).Error);
        }

        [Test]
        public void Decimals_DoNotDependOnTheLanguage()
        {
            var previous = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
                Assert.AreEqual(1f, Calculate(VAggregatorFormula.Parse("0.5 * A").Generate(name => name.text)));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = previous;
            }
        }

        [Test]
        public void Names_AreListedOnce_AndQuotedOnesApart()
        {
            var names = VAggregatorFormula.Parse("A - B * A + \"A\"").Names;
            CollectionAssert.AreEqual(new[] { "A", "B", "A" }, names.Select(name => name.text));
            CollectionAssert.AreEqual(new[] { false, false, true }, names.Select(name => name.quoted));
        }

        [TestCase("Smile - Smile * SmileX", "\"FT/a\" - \"FT/a\" * SmileX")]
        [TestCase("\"Smile\" + Smile", "\"Smile\" + \"FT/a\"")]
        [TestCase("My/Smile + 2 * Smile", "My/Smile + 2 * \"FT/a\"")]
        [TestCase("|Smile|", "|\"FT/a\"|")]
        public void ReplacingAName_OnlyChangesThatName(string text, string expected)
        {
            Assert.AreEqual(expected, VAggregatorFormula.ReplaceName(text, new VAggregatorFormula.Name("Smile", false), "FT/a"));
        }

        /// Random formulas, compared with their value calculated apart.
        [Test]
        public void RandomFormulas_AreCalculatedCorrectly()
        {
            var random = new System.Random(11);
            for (var i = 0; i < 2000; i++)
            {
                var (text, expected) = RandomFormula(random, 4);
                var formula = VAggregatorFormula.Parse(text);
                Assert.IsNull(formula.Error, text);
                var actual = Calculate(formula.Generate(name => name.text));
                Assert.AreEqual(expected, actual, 1e-3f * System.Math.Max(1f, System.Math.Abs(expected)), text);
            }
        }

        private static (string, float) RandomFormula(System.Random random, int depth)
        {
            if (depth == 0 || random.Next(5) == 0)
            {
                if (random.Next(3) == 0)
                {
                    var number = random.Next(0, 5);
                    return (number.ToString(), number);
                }
                var name = "ABCD"[random.Next(4)].ToString();
                return (name, Values[name]);
            }

            var (a, x) = RandomFormula(random, depth - 1);
            bool IsClear(float value) => value == 0f || System.Math.Abs(value) > 0.01f; // Not where rounding mistakes would matter
            switch (random.Next(9))
            {
                case 7 when IsClear(x): return ($"(not {a})", x == 0f ? 1f : 0f);
                case 8 when IsClear(x):
                    var (c, z) = RandomFormula(random, depth - 1);
                    if (!IsClear(z) || !IsClear(x - z)) return (a, x);
                    float Number(bool truth) => truth ? 1f : 0f;
                    switch (random.Next(7))
                    {
                        case 0: return ($"(({a}) > ({c}))", Number(x - z > 0.01f));
                        case 1: return ($"(({a}) < ({c}))", Number(z - x > 0.01f));
                        case 2 when System.Math.Abs(x - z) > 0.01f: return ($"(({a}) >= ({c}))", Number(x > z));
                        case 3 when System.Math.Abs(x - z) > 0.01f: return ($"(({a}) <= ({c}))", Number(x < z));
                        case 4: return ($"(({a}) and ({c}))", Number(x != 0f && z != 0f));
                        case 5: return ($"(({a}) xor ({c}))", Number(x != 0f != (z != 0f)));
                        default: return ($"(({a}) or ({c}))", Number(x != 0f || z != 0f));
                    }
                case 3 when System.Math.Abs(x * 2f - System.Math.Round(x * 2f)) > 0.01f: return ($"floor({a})", (float)System.Math.Floor(x)); // Not where rounding mistakes would matter
                case 0: return ($"-({a})", -x);
                case 1: return ($"|{a}|", System.Math.Abs(x));
                case 2: return ($"remap({a}, 0, 2, 1, 2)", 1f + x / 2f);
                default:
                    var (b, y) = RandomFormula(random, depth - 1);
                    switch (random.Next(4))
                    {
                        // A divisor close to zero would only compare rounding mistakes
                        case 2 when System.Math.Abs(y) > 0.1f: return ($"({a}) / ({b})", x / y);
                        case 0: return ($"({a} + {b})", x + y);
                        case 1: return ($"({a} - ({b}))", x - y);
                        default: return ($"({a}) * ({b})", x * y);
                    }
            }
        }

        // ---------- from steps to text ----------

        [TestCase("A - B", "A - B")]
        [TestCase("A - B - C", "A - B - C")]
        [TestCase("A - (B - C)", "A - (B - C)")]
        [TestCase("(A - B) * (C - D)", "(A - B) * (C - D)")]
        [TestCase("|A - B| + C * D", "|A - B| + C * D")]
        [TestCase("A - B * C", "A - B * C")]
        [TestCase("(A + B) * 0.5", "(A + B) * 0.5")]
        [TestCase("-A", "-A")]
        [TestCase("-(A * B)", "-(A * B)")]
        [TestCase("abs(abs(A) - B)", "||A| - B|")]
        [TestCase("A * -2", "A * -2")]
        [TestCase("remap(A, -1, 1, 0, 2.5)", "remap(A, -1, 1, 0, 2.5)")]
        [TestCase("remapClamped(A - B, 0, 1, 0, 100) + C", "remapClamped(A - B, 0, 1, 0, 100) + C")]
        [TestCase("2 * curve(A - B)", "2 * curve(A - B)")]
        [TestCase("0.00001 * A", "0.00001 * A")]
        [TestCase("A / B", "A / B")]
        [TestCase("ceil(A) - floor(B - C) * round(A / B)", "ceil(A) - floor(B - C) * round(A / B)")]
        [TestCase("A / B / C", "A / B / C")]
        [TestCase("A / (B / C)", "A / (B / C)")]
        [TestCase("A / (B * C)", "A / (B * C)")]
        [TestCase("(A - B) / (C - D)", "(A - B) / (C - D)")]
        [TestCase("divide(A - B, C - D, 5) * 2", "divide(A - B, C - D, 5) * 2")]
        [TestCase("divide(A, B, 0)", "A / B")]
        [TestCase("repeat(A - B, C + 1) * 2", "repeat(A - B, C + 1) * 2")]
        [TestCase("cos(A) + sin(A - B) * tan(C)", "cos(A) + sin(A - B) * tan(C)")]
        [TestCase("ACOS(A, 0) - asin(A, 1.5) - tan(B, -2) - atan(C)", "acos(A) - asin(A, 1.5) - tan(B, -2) - atan(C)")]
        [TestCase("divide(A, B, -1.5)", "divide(A, B, -1.5)")]
        [TestCase("A>B", "A > B")]
        [TestCase("A + 1 <= B * 2", "A + 1 <= B * 2")]
        [TestCase("(A > B) + (B >= C)", "(A > B) + (B >= C)")]
        [TestCase("(A > B) > (B < C)", "(A > B) > (B < C)")]
        [TestCase("A && B || !C", "A and B or not C")]
        [TestCase("A and (B or C)", "A and (B or C)")]
        [TestCase("(B or C) and A", "(B or C) and A")]
        [TestCase("A or B and (C xor (D or A))", "A or B and (C xor (D or A))")]
        [TestCase("A + B * C", "A + B * C")]
        [TestCase("A * (B + C)", "A * (B + C)")]
        [TestCase("(A or B) and (C or D)", "(A or B) and (C or D)")]
        [TestCase("A > B xor (B or C)", "A > B xor (B or C)")]
        [TestCase("not (A and B)", "not (A and B)")]
        [TestCase("not A > B", "not A > B")]
        [TestCase("!A * 2", "(not A) * 2")]
        [TestCase("!A > B", "(not A) > B")]
        [TestCase("!!A", "not (not A)")]
        [TestCase("abs(not A)", "|not A|")]
        [TestCase("abs(not |A|)", "|not |A||")]
        public void Steps_CanBeWrittenAsAFormula(string text, string expected) => Assert.AreEqual(expected, Write(Steps(text)));

        [Test]
        public void StepsWhichCountAsZero_AreWrittenAsZero()
        {
            var steps = Steps("A - B");
            steps[0].address.path = "";
            steps[1].operand = HVRVixxyAggregatorOperandKind.Line;
            steps[1].line = 5;
            Assert.AreEqual("0 - 0", Write(steps));
            Assert.AreEqual("0", Write(System.Array.Empty<HVRVixxyAggregatorStep>()));
            Assert.AreEqual("0 + B", Write(new[] { Steps("A + B")[1] }), "without Start, the value begins at 0");
        }

        [Test]
        public void AFormulaWhichWouldBeEndless_IsNotWritten()
        {
            // Every line adds the previous one to itself: the text doubles each time
            var steps = new HVRVixxyAggregatorStep[60];
            steps[0] = Steps("A")[0];
            for (var i = 1; i < steps.Length; i++)
            {
                steps[i] = HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Add);
                steps[i].operand = HVRVixxyAggregatorOperandKind.Line;
                steps[i].line = i - 1;
            }
            Assert.IsNull(Write(steps));
        }

        /// The inputs are often 0, which decides most of these.
        [Test]
        public void SkippingSteps_NeverChangesTheResult()
        {
            var random = new System.Random(23);
            var skipped = 0;
            for (var i = 0; i < 3000; i++)
            {
                var steps = new HVRVixxyAggregatorStep[random.Next(1, 14)];
                for (var j = 0; j < steps.Length; j++)
                {
                    var operations = new[]
                    {
                        HVRVixxyAggregatorOperation.And, HVRVixxyAggregatorOperation.Or, HVRVixxyAggregatorOperation.Multiply, HVRVixxyAggregatorOperation.Multiply, HVRVixxyAggregatorOperation.Start,
                        HVRVixxyAggregatorOperation.Add, HVRVixxyAggregatorOperation.Subtract, HVRVixxyAggregatorOperation.Not, HVRVixxyAggregatorOperation.Divide
                    };
                    steps[j] = HVRVixxyAggregatorStep.New(operations[random.Next(operations.Length)]);
                    steps[j].operand = (HVRVixxyAggregatorOperandKind)random.Next(3);
                    steps[j].number = random.Next(3);
                    steps[j].line = random.Next(-1, j + 1); // Some of these are not valid
                    steps[j].address = new HVRAddressSelector { path = "ABCD"[random.Next(4)].ToString() };
                }
                var bake = HVRVixxyAggregatorBake.Of(steps);
                for (var k = 0; k < 10; k++)
                {
                    var inputs = bake.inputs.Select(_ => (float)random.Next(-1, 2)).ToArray();
                    var lines = Enumerable.Repeat(float.NaN, steps.Length).ToArray(); // Using a skipped line would be noticed
                    Assert.AreEqual(bake.Evaluate(inputs, new float[steps.Length], true), bake.Evaluate(inputs, lines), string.Join("; ", steps.Select(Describe)));
                    if (lines.Any(float.IsNaN)) skipped++;
                }
            }
            Assert.Greater(skipped, 3000, "this has to be about formulas which skip steps");
        }

        /// The number of steps which are calculated, when the values are (A, B, C, D).
        [TestCase("A and (B or C)", 0f, 1f, 1f, 0f, 2)]
        [TestCase("A and (B or C)", 1f, 1f, 1f, 0f, 4)]
        [TestCase("A or (B and C)", 1f, 1f, 1f, 0f, 2)]
        [TestCase("A or (B and C)", 0f, 1f, 1f, 0f, 4)]
        [TestCase("A * (B + C)", 0f, 1f, 1f, 0f, 2)]
        [TestCase("(B + C) * A", 0f, 1f, 1f, 0f, 1, TestName = "The last value decides too")]
        [TestCase("(A > 0.5) and |B - C| > D", 0f, 1f, 1f, 0f, 3)]
        [TestCase("(A - B) * |C - D|", 1f, 1f, 1f, 0f, 3)]
        [TestCase("D + A * (B + C)", 0f, 1f, 1f, 5f, 4, TestName = "What is used later is kept")]
        [TestCase("A - B - C", 0f, 0f, 0f, 0f, 3)]
        [TestCase("A * B", 0f, 0f, 0f, 0f, 2, TestName = "One step is not worth skipping")]
        public void StepsWhichDoNotMatter_AreSkipped(string text, float a, float b, float c, float d, int calculated)
        {
            var steps = Steps(text);
            var bake = HVRVixxyAggregatorBake.Of(steps);
            var lines = Enumerable.Repeat(float.NaN, steps.Length).ToArray();
            var values = new Dictionary<string, float> { { "A", a }, { "B", b }, { "C", c }, { "D", d } };
            var inputs = bake.inputs.Select(input => values[input]).ToArray();
            var result = bake.Evaluate(inputs, lines);
            Assert.AreEqual(calculated, lines.Count(line => !float.IsNaN(line)));
            Assert.AreEqual(result, bake.Evaluate(inputs, lines, true));
            Assert.IsFalse(lines.Any(float.IsNaN), "the inspector shows every line");
        }

        /// Random formulas, turned into steps, then into text, then into steps again.
        [Test]
        public void WhatIsWritten_CalculatesTheSame()
        {
            var random = new System.Random(17);
            for (var i = 0; i < 2000; i++)
            {
                var (text, expected) = RandomFormula(random, 4);
                var written = Write(Steps(text));
                if (written == null) continue;
                var formula = VAggregatorFormula.Parse(written);
                Assert.IsNull(formula.Error, written);
                Assert.AreEqual(expected, Calculate(formula.Generate(name => name.text)), 1e-3f * System.Math.Max(1f, System.Math.Abs(expected)), $"{text}\n{written}");
            }
        }

        [TestCase(0.1f)]
        [TestCase(-123.456f)]
        [TestCase(1e-7f)]
        [TestCase(1e12f)]
        [TestCase(1f / 3f)]
        public void Numbers_AreWrittenExactly(float number)
        {
            var step = HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Start);
            step.operand = HVRVixxyAggregatorOperandKind.Number;
            step.number = number;
            var written = Write(new[] { step });
            Assert.AreEqual(number, Calculate(Steps(written)), written);
        }

        [Test]
        public void AddressesNamedLikeAnOperation_CanBeUsed()
        {
            foreach (var word in new[] { "and", "Or", "XOR", "not" })
            {
                Assert.IsFalse(VAggregatorFormula.IsBareName(word), "it is written between quotes");
                Assert.IsNotNull(VAggregatorFormula.Parse(word).Error);
                CollectionAssert.AreEqual(new[] { word, "A" }, VAggregatorFormula.Parse($"\"{word}\" and A").Names.Select(name => name.text));
            }
            Assert.AreEqual("notes", VAggregatorFormula.Parse("notes and orange").Names[0].text);
            Assert.AreEqual("orange", VAggregatorFormula.Parse("notes and orange").Names[1].text);
        }

        private static string Write(HVRVixxyAggregatorStep[] steps) => VAggregatorFormula.FromSteps(steps, address => address);

        // ---------- steps ----------

        [Test]
        public void MovingAStep_KeepsTheLinesItIsUsedBy()
        {
            // A, B, then A + "line 2"
            var steps = Steps("(A - B) * (C - D)");
            var moved = VAggregatorSteps.Move(steps, 0, 1);
            CollectionAssert.AreEqual(new[] { "Subtract B", "Start A", "Start C", "Subtract D", "Multiply line 1" }, moved.Select(Describe));
            CollectionAssert.AreEqual(steps.Select(Describe), VAggregatorSteps.Move(moved, 1, 0).Select(Describe));
            CollectionAssert.AreEqual(new[] { "Subtract B", "Start C", "Subtract D", "Multiply line 1", "Start A" }, VAggregatorSteps.Move(steps, 0, 4).Select(Describe));
        }

        [Test]
        public void RemovingAStep_KeepsTheOtherLines()
        {
            var steps = Steps("(A - B) * (C - D)");
            CollectionAssert.AreEqual(new[] { "Subtract B", "Start C", "Subtract D", "Multiply line 1" }, VAggregatorSteps.Remove(steps, 0).Select(Describe));
            CollectionAssert.AreEqual(new[] { "Start A", "Start C", "Subtract D", "Multiply line 0" }, VAggregatorSteps.Remove(steps, 1).Select(Describe), "line 0 does not exist: the inspector warns about it");
        }

        [Test]
        public void ComparingSteps_IgnoresWhatTheyDoNotUse()
        {
            var a = Steps("A - 2");
            var b = Steps("A - 2");
            b[0].number = 5f;
            b[1].address.path = "Unused";
            b[1].fromMin = 9f;
            Assert.IsTrue(VAggregatorSteps.AreSame(a, b));
            b[1].number = 3f;
            Assert.IsFalse(VAggregatorSteps.AreSame(a, b));
            Assert.IsFalse(VAggregatorSteps.AreSame(a, Steps("A")));
            Assert.IsFalse(VAggregatorSteps.AreSame(Steps("remap(A, 0, 1, 0, 1)"), Steps("remapClamped(A, 0, 1, 0, 1)")));
            Assert.IsFalse(VAggregatorSteps.AreSame(Steps("A"), Steps("B")));
            Assert.IsFalse(VAggregatorSteps.AreSame(Steps("A / B"), Steps("divide(A, B, 1)")));
            Assert.IsFalse(VAggregatorSteps.AreSame(Steps("acos(A)"), Steps("acos(A, 1)")));
        }

        // ---------- helpers ----------

        private static HVRVixxyAggregatorStep[] Steps(string text) => VAggregatorFormula.Parse(text).Generate(name => name.text);

        private static float Calculate(HVRVixxyAggregatorStep[] steps)
        {
            var bake = HVRVixxyAggregatorBake.Of(steps);
            var inputs = bake.inputs.Select(input => Values[input]).ToArray();
            var result = bake.Evaluate(inputs, new float[steps.Length]);
            Assert.AreEqual(bake.Evaluate(inputs, new float[steps.Length], true), result, "skipping steps never changes the result");
            return result;
        }

        private static void AssertSteps(string text, params string[] expected) => CollectionAssert.AreEqual(expected, Steps(text).Select(Describe).ToArray());

        internal static string Describe(HVRVixxyAggregatorStep step)
        {
            if (!step.HasOperand) return step.operation.ToString();
            return step.operand switch
            {
                HVRVixxyAggregatorOperandKind.Number => $"{step.operation} {HVRVixxyAggregatorEditor.Text(step.number)}",
                HVRVixxyAggregatorOperandKind.Line => $"{step.operation} line {step.line + 1}",
                _ => $"{step.operation} {step.address.path}"
            };
        }
    }
}
