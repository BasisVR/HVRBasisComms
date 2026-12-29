using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HVR.Basis.Comms;

namespace HVR.Vixxy.Editor
{
    /// Turns a text such as "(A - B) * |C|" into the steps of an aggregator.
    internal class VAggregatorFormula
    {
        internal const string FunctionAbs = "abs";
        internal const string FunctionRemap = "remap";
        internal const string FunctionRemapClamped = "remapClamped";
        internal const string FunctionCurve = "curve";
        internal const string FunctionDivide = "divide";
        internal const string FunctionCeil = "ceil";
        internal const string FunctionFloor = "floor";
        internal const string FunctionRound = "round";
        internal const string FunctionRepeat = "repeat";
        /// The ones which can have no result accept it as a second value: acos(A, 5)
        private static readonly Dictionary<string, HVRVixxyAggregatorOperation> Trigonometry = new(StringComparer.OrdinalIgnoreCase)
        {
            { "cos", HVRVixxyAggregatorOperation.Cos }, { "sin", HVRVixxyAggregatorOperation.Sin }, { "tan", HVRVixxyAggregatorOperation.Tan },
            { "acos", HVRVixxyAggregatorOperation.Acos }, { "asin", HVRVixxyAggregatorOperation.Asin }, { "atan", HVRVixxyAggregatorOperation.Atan }
        };
        internal const string WordAnd = "and";
        internal const string WordOr = "or";
        internal const string WordXor = "xor";
        internal const string WordNot = "not";
        private const int MaximumDepth = 300; // The parser is recursive

        /// Null if the text is valid.
        internal string Error { get; private set; }
        /// Where the mistake is in the text, starting from 0.
        internal int ErrorPosition { get; private set; }
        /// The names of the addresses, each of them once, in the order they appear.
        internal readonly List<Name> Names = new();

        private Node _root;
        private readonly string _text;
        private int _position;
        private int _depth;
        /// Inside | |, so that || closes two of them instead of meaning or.
        private bool _isInsideBars;

        /// Quoted names are exact addresses.
        internal readonly struct Name : IEquatable<Name>
        {
            internal readonly string text;
            internal readonly bool quoted;

            internal Name(string text, bool quoted)
            {
                this.text = text;
                this.quoted = quoted;
            }

            public bool Equals(Name other) => text == other.text && quoted == other.quoted;
            public override bool Equals(object obj) => obj is Name other && Equals(other);
            public override int GetHashCode() => text.GetHashCode();
        }

        private enum Kind { Variable, Number, Add, Subtract, Multiply, Divide, Negate, Absolute, Ceil, Floor, Round, Remap, Curve, Trigonometry, Repeat, Boolean, Not }

        private class Node
        {
            internal Kind kind;
            internal HVRVixxyAggregatorOperation operation; // Of Trigonometry and Boolean
            internal Name name;
            internal float number;
            internal Node a, b;
            internal float fromMin, fromMax, toMin, toMax;
            internal bool clamp;
            internal float whenUndefined;
            internal int depth;

            internal bool IsOperand => kind == Kind.Variable || kind == Kind.Number;
        }

        private class FormulaException : Exception
        {
            internal readonly int position;
            internal FormulaException(int position, string message) : base(message) { this.position = position; }
        }

        private VAggregatorFormula(string text) { _text = text ?? ""; }

        internal static VAggregatorFormula Parse(string text)
        {
            var formula = new VAggregatorFormula(text);
            try
            {
                formula.SkipSpaces();
                if (formula.AtEnd) throw new FormulaException(0, "Type a formula, such as A - B");
                formula._root = formula.Expression();
                if (!formula.AtEnd) throw formula.Unexpected();
            }
            catch (FormulaException ex)
            {
                formula.Error = ex.Message;
                formula.ErrorPosition = Math.Min(ex.position, formula._text.Length);
                formula._root = null;
            }
            return formula;
        }

        // ---------- reading the text ----------

        private bool AtEnd => _position >= _text.Length;
        private char Current => AtEnd ? '\0' : _text[_position];

        private void SkipSpaces()
        {
            while (!AtEnd && char.IsWhiteSpace(_text[_position])) _position++;
        }

        private bool Take(char symbol)
        {
            if (Current != symbol) return false;
            _position++;
            SkipSpaces();
            return true;
        }

        /// The symbols have to be next to each other.
        private bool Take(string symbols)
        {
            if (string.CompareOrdinal(_text, _position, symbols, 0, symbols.Length) != 0) return false;
            _position += symbols.Length;
            SkipSpaces();
            return true;
        }

        private bool IsAtWord(string word)
        {
            var end = _position + word.Length;
            return string.Compare(_text, _position, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0 && (end >= _text.Length || !IsNamePart(_text[end]));
        }

        private bool TakeWord(string word)
        {
            if (!IsAtWord(word)) return false;
            _position += word.Length;
            SkipSpaces();
            return true;
        }

        private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_' || c == '@';
        private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@' || c == '/' || c == '.';

        // From what is calculated last to what is calculated first

        private Node Expression()
        {
            var left = ExclusiveOr();
            while (TakeWord(WordOr) || !_isInsideBars && Take("||")) left = Boolean(HVRVixxyAggregatorOperation.Or, left, ExclusiveOr());
            return left;
        }

        private Node ExclusiveOr()
        {
            var left = And();
            while (TakeWord(WordXor)) left = Boolean(HVRVixxyAggregatorOperation.Xor, left, And());
            return left;
        }

        private Node And()
        {
            var left = Not();
            while (TakeWord(WordAnd) || Take("&&")) left = Boolean(HVRVixxyAggregatorOperation.And, left, Not());
            return left;
        }

        /// The word is about the whole comparison after it, unlike the symbol !
        private Node Not()
        {
            var count = 0;
            while (TakeWord(WordNot)) count++;
            var inside = Comparison();
            for (var i = 0; i < count; i++) inside = Not(inside); // Twice is not the same as nothing: the result is 1 or 0
            return inside;
        }

        private Node Comparison()
        {
            var left = Sum();
            if (!TryTakeComparison(out var operation)) return left;
            var result = Boolean(operation, left, Sum());
            var next = _position;
            if (TryTakeComparison(out _)) throw new FormulaException(next, "Only two values can be compared. Use and: A < B and B < C");
            return result;
        }

        private bool TryTakeComparison(out HVRVixxyAggregatorOperation operation)
        {
            operation = HVRVixxyAggregatorOperation.GreaterThan;
            if (Take(">=") || Take('\u2265')) operation = HVRVixxyAggregatorOperation.GreaterOrEqual;
            else if (Take("<=") || Take('\u2264')) operation = HVRVixxyAggregatorOperation.LessOrEqual;
            else if (Take('<')) operation = HVRVixxyAggregatorOperation.LessThan;
            else return Take('>');
            return true;
        }

        private Node Sum()
        {
            var left = Term();
            while (true)
            {
                if (Take('+')) left = Combine(Kind.Add, left, Term());
                else if (Take('-') || Take('\u2212')) left = Combine(Kind.Subtract, left, Term());
                else return left;
            }
        }

        private Node Term()
        {
            var left = Unary();
            while (true)
            {
                if (Take('*') || Take('\u00D7')) left = Combine(Kind.Multiply, left, Unary());
                // Names may contain this symbol: after a name, it is only a division if there is a space before it
                else if (Take('/') || Take('\u00F7')) left = Combine(Kind.Divide, left, Unary());
                else return left;
            }
        }

        private Node Unary()
        {
            _depth++;
            if (_depth > MaximumDepth) throw TooLong();
            try
            {
                if (Take('-') || Take('\u2212')) return Negate(Unary());
                if (Take('+')) return Unary();
                if (Take('!') || TakeWord(WordNot)) return Not(Unary());
                return Primary();
            }
            finally
            {
                _depth--;
            }
        }

        private Node Primary()
        {
            var start = _position;
            if (AtEnd) throw new FormulaException(start, "Something is missing at the end");
            if (Take('('))
            {
                var inside = Inside(false);
                if (!Take(')')) throw AtEnd ? new FormulaException(start, "This bracket is never closed") : Unexpected();
                return inside;
            }
            if (Take('|'))
            {
                var inside = Inside(true);
                if (!Take('|')) throw AtEnd ? new FormulaException(start, "This | is never closed") : Unexpected();
                return Absolute(inside);
            }
            if (Current == '"') return Variable(QuotedName(), true);
            if (char.IsDigit(Current) || Current == '.') return Number();
            if (IsNameStart(Current))
            {
                while (!AtEnd && IsNamePart(Current)) _position++;
                var name = _text.Substring(start, _position - start);
                if (name.EndsWith("/", StringComparison.Ordinal)) throw new FormulaException(_position - 1, "To divide, put a space before /");
                if (IsReserved(name)) throw new FormulaException(start, $"Something is missing before {name}. An address with this name has to be between quotes");
                SkipSpaces();
                if (Current == '(') return Function(name, start);
                return Variable(name, false);
            }
            throw Unexpected();
        }

        private Node Inside(bool bars)
        {
            var previous = _isInsideBars;
            _isInsideBars = bars;
            var inside = Expression();
            _isInsideBars = previous;
            return inside;
        }

        private string QuotedName()
        {
            var start = _position;
            var end = _text.IndexOf('"', start + 1);
            if (end < 0) throw new FormulaException(start, "This quote is never closed");
            var name = _text.Substring(start + 1, end - start - 1);
            if (string.IsNullOrWhiteSpace(name)) throw new FormulaException(start, "There is no address between these quotes");
            _position = end + 1;
            SkipSpaces();
            return name;
        }

        private Node Number()
        {
            var start = _position;
            while (char.IsDigit(Current) || Current == '.') _position++;
            var text = _text.Substring(start, _position - start);
            if (!float.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) || float.IsInfinity(number))
            {
                throw new FormulaException(start, $"{text} is not a number");
            }
            if (IsNamePart(Current) && Current != '/') throw new FormulaException(start, "A name which starts with a digit has to be between quotes");
            SkipSpaces();
            return new Node { kind = Kind.Number, number = number, depth = 1 };
        }

        private Node Function(string name, int start)
        {
            Take('(');
            var wasInsideBars = _isInsideBars;
            _isInsideBars = false;
            var result = FunctionOf(name, start);
            _isInsideBars = wasInsideBars;
            return result;
        }

        private Node FunctionOf(string name, int start)
        {
            var isAbs = name.Equals(FunctionAbs, StringComparison.OrdinalIgnoreCase);
            var isRemap = name.Equals(FunctionRemap, StringComparison.OrdinalIgnoreCase);
            var isRemapClamped = name.Equals(FunctionRemapClamped, StringComparison.OrdinalIgnoreCase);
            var isCurve = name.Equals(FunctionCurve, StringComparison.OrdinalIgnoreCase);
            var isDivide = name.Equals(FunctionDivide, StringComparison.OrdinalIgnoreCase);
            var isCeil = name.Equals(FunctionCeil, StringComparison.OrdinalIgnoreCase);
            var isFloor = name.Equals(FunctionFloor, StringComparison.OrdinalIgnoreCase);
            var isRound = name.Equals(FunctionRound, StringComparison.OrdinalIgnoreCase);
            var isRepeat = name.Equals(FunctionRepeat, StringComparison.OrdinalIgnoreCase);
            var isTrigonometry = Trigonometry.TryGetValue(name, out var trigonometry);
            if (!isAbs && !isRemap && !isRemapClamped && !isCurve && !isDivide && !isCeil && !isFloor && !isRound && !isRepeat && !isTrigonometry)
            {
                throw new FormulaException(start, $"There is no function named {name}. The functions are {FunctionAbs}, {FunctionRemap}, {FunctionRemapClamped}, {FunctionCurve}, {FunctionDivide}, {FunctionCeil}, {FunctionFloor}, {FunctionRound}, {FunctionRepeat}, {string.Join(", ", Trigonometry.Keys)}. To multiply, use *");
            }

            var inside = Expression();
            if (isAbs || isCurve || isCeil || isFloor || isRound)
            {
                CloseFunction(start, name, 1);
                if (isAbs) return Absolute(inside);
                return new Node { kind = isCeil ? Kind.Ceil : isFloor ? Kind.Floor : isRound ? Kind.Round : Kind.Curve, a = inside, depth = Deeper(inside) };
            }

            if (isDivide) return Division(inside, start, name);
            if (isRepeat)
            {
                const string usage = "repeat takes 2 values: repeat(value, length)";
                if (!Take(',')) throw AtEnd ? new FormulaException(start, "This function is never closed") : new FormulaException(_position, usage);
                var length = Expression();
                if (Current == ',') throw new FormulaException(_position, usage);
                CloseFunction(start, name, 2);
                return Combine(Kind.Repeat, inside, length);
            }
            if (isTrigonometry)
            {
                var step = HVRVixxyAggregatorStep.New(trigonometry);
                var whenUndefined = 0f;
                if (step.CanBeUndefined && Take(',')) whenUndefined = WhenUndefined("The result when there is none");
                if (step.CanBeUndefined && Current == ',') throw new FormulaException(_position, $"{name} takes 1 or 2 values: {name}(value, result when there is none)");
                CloseFunction(start, name, 1);
                return new Node { kind = Kind.Trigonometry, operation = trigonometry, a = inside, whenUndefined = whenUndefined, depth = Deeper(inside) };
            }

            var numbers = new float[4];
            for (var i = 0; i < 4; i++)
            {
                if (!Take(',')) throw AtEnd ? new FormulaException(start, "This function is never closed") : NeedsFiveValues(name);
                var numberStart = _position;
                var node = Expression();
                if (node.kind != Kind.Number) throw new FormulaException(numberStart, $"The ranges of {name} have to be numbers");
                numbers[i] = node.number;
            }
            CloseFunction(start, name, 5);
            return new Node
            {
                kind = Kind.Remap, a = inside, depth = Deeper(inside),
                fromMin = numbers[0], fromMax = numbers[1], toMin = numbers[2], toMax = numbers[3], clamp = isRemapClamped
            };
        }

        /// divide(A, B, 5) is A / B, or 5 when B is 0
        private Node Division(Node value, int start, string name)
        {
            const string usage = "divide takes 2 or 3 values: divide(value, divisor, result when dividing by zero)";
            if (!Take(',')) throw AtEnd ? new FormulaException(start, "This function is never closed") : new FormulaException(_position, usage);
            var divisor = Expression();
            var whenUndefined = 0f;
            if (Take(',')) whenUndefined = WhenUndefined("The result when dividing by zero");
            if (Current == ',') throw new FormulaException(_position, usage);
            CloseFunction(start, name, 3);
            return Combine(Kind.Divide, value, divisor, whenUndefined);
        }

        private float WhenUndefined(string whatItIs)
        {
            var start = _position;
            var node = Expression();
            if (node.kind != Kind.Number) throw new FormulaException(start, $"{whatItIs} has to be a number");
            return node.number;
        }

        private void CloseFunction(int start, string name, int valueCount)
        {
            if (Take(')')) return;
            if (AtEnd) throw new FormulaException(start, "This function is never closed");
            if (Current == ',') throw valueCount == 5 ? NeedsFiveValues(name) : new FormulaException(_position, $"{name} only takes one value");
            throw Unexpected();
        }

        private FormulaException NeedsFiveValues(string name) =>
            new FormulaException(_position, $"{name} takes 5 values: {name}(value, from minimum, from maximum, to minimum, to maximum)");

        private FormulaException Unexpected()
        {
            if (AtEnd) return new FormulaException(_position, "Something is missing at the end");
            switch (Current)
            {
                case ')': return new FormulaException(_position, "This bracket was never opened, or something is missing before it");
                case '/': return new FormulaException(_position, "Something is missing before /");
                case ',': return new FormulaException(_position, "Unexpected comma. Decimals are written with a point, such as 0.5");
                case '>':
                case '<': return new FormulaException(_position, $"Something is missing before {Current}");
                case '=': return new FormulaException(_position, "To compare, use > < >= or <=");
                case '*': return new FormulaException(_position, "Something is missing before *");
                case '|': return new FormulaException(_position, "Something is missing before |");
                default:
                    if (IsNamePart(Current) || Current == '"' || Current == '(') return new FormulaException(_position, "An operation is missing here, such as + - * / > and. A name with spaces has to be between quotes");
                    return new FormulaException(_position, $"\"{Current}\" cannot be used here. A name with symbols has to be between quotes");
            }
        }

        private FormulaException TooLong() => new FormulaException(_position, "This formula is too long. Use several values");

        // ---------- building ----------

        private Node Variable(string text, bool quoted)
        {
            var name = new Name(text, quoted);
            if (!Names.Contains(name)) Names.Add(name);
            return new Node { kind = Kind.Variable, name = name, depth = 1 };
        }

        private int Deeper(Node a, Node b = null)
        {
            var depth = 1 + Math.Max(a.depth, b?.depth ?? 0);
            if (depth > MaximumDepth) throw TooLong(); // Generating is recursive too
            return depth;
        }

        /// Calculations between numbers are done here, they do not need a step.
        private Node Combine(Kind kind, Node a, Node b, float whenUndefined = 0f)
        {
            if (a.kind == Kind.Number && b.kind == Kind.Number)
            {
                var number = kind switch
                {
                    Kind.Add => a.number + b.number,
                    Kind.Subtract => a.number - b.number,
                    Kind.Divide => HVRVixxyAggregatorBake.Divide(a.number, b.number, whenUndefined),
                    Kind.Repeat => HVRVixxyAggregatorBake.Repeat(a.number, b.number),
                    _ => a.number * b.number
                };
                return new Node { kind = Kind.Number, number = number, depth = 1 };
            }
            // Adding the opposite is subtracting
            if (b.kind == Kind.Negate && (kind == Kind.Add || kind == Kind.Subtract))
            {
                b = b.a;
                kind = kind == Kind.Add ? Kind.Subtract : Kind.Add;
            }
            return new Node { kind = kind, a = a, b = b, whenUndefined = whenUndefined, depth = Deeper(a, b) };
        }

        private Node Negate(Node a)
        {
            if (a.kind == Kind.Number) return new Node { kind = Kind.Number, number = -a.number, depth = 1 };
            if (a.kind == Kind.Negate) return a.a;
            return new Node { kind = Kind.Negate, a = a, depth = Deeper(a) };
        }

        private Node Boolean(HVRVixxyAggregatorOperation operation, Node a, Node b)
        {
            if (a.kind == Kind.Number && b.kind == Kind.Number) return new Node { kind = Kind.Number, number = HVRVixxyAggregatorBake.Boolean(operation, a.number, b.number), depth = 1 };
            return new Node { kind = Kind.Boolean, operation = operation, a = a, b = b, depth = Deeper(a, b) };
        }

        private Node Not(Node a)
        {
            if (a.kind == Kind.Number) return new Node { kind = Kind.Number, number = HVRVixxyAggregatorBake.Boolean(HVRVixxyAggregatorOperation.Not, a.number, 0f), depth = 1 };
            return new Node { kind = Kind.Not, a = a, depth = Deeper(a) };
        }

        private Node Absolute(Node a)
        {
            if (a.kind == Kind.Number) return new Node { kind = Kind.Number, number = Math.Abs(a.number), depth = 1 };
            return new Node { kind = Kind.Absolute, a = a, depth = Deeper(a) };
        }

        // ---------- generating ----------

        /// The steps, with the address that addressOf gives for each name.
        internal HVRVixxyAggregatorStep[] Generate(Func<Name, string> addressOf)
        {
            if (_root == null) throw new InvalidOperationException("The formula is not valid");
            var steps = new List<HVRVixxyAggregatorStep>();
            Emit(_root, steps, addressOf);
            return steps.ToArray();
        }

        /// Adds the steps which calculate that node. The last one has its result.
        private static void Emit(Node node, List<HVRVixxyAggregatorStep> steps, Func<Name, string> addressOf)
        {
            switch (node.kind)
            {
                case Kind.Variable:
                case Kind.Number:
                    EmitOperand(HVRVixxyAggregatorOperation.Start, node, steps, addressOf);
                    break;
                case Kind.Negate:
                    Emit(node.a, steps, addressOf);
                    EmitOperand(HVRVixxyAggregatorOperation.Multiply, new Node { kind = Kind.Number, number = -1f }, steps, addressOf);
                    break;
                case Kind.Absolute:
                    Emit(node.a, steps, addressOf);
                    steps.Add(HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Absolute));
                    break;
                case Kind.Not:
                    Emit(node.a, steps, addressOf);
                    steps.Add(HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Not));
                    break;
                case Kind.Ceil:
                case Kind.Floor:
                case Kind.Round:
                    Emit(node.a, steps, addressOf);
                    steps.Add(HVRVixxyAggregatorStep.New(node.kind == Kind.Ceil ? HVRVixxyAggregatorOperation.Ceil : node.kind == Kind.Floor ? HVRVixxyAggregatorOperation.Floor : HVRVixxyAggregatorOperation.Round));
                    break;
                case Kind.Trigonometry:
                    Emit(node.a, steps, addressOf);
                    var trigonometry = HVRVixxyAggregatorStep.New(node.operation);
                    trigonometry.whenUndefined = node.whenUndefined;
                    steps.Add(trigonometry);
                    break;
                case Kind.Curve:
                    // A text cannot describe a curve: it is drawn in the step
                    Emit(node.a, steps, addressOf);
                    steps.Add(HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Curve));
                    break;
                case Kind.Remap:
                    Emit(node.a, steps, addressOf);
                    var remap = HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Remap);
                    remap.fromMin = node.fromMin;
                    remap.fromMax = node.fromMax;
                    remap.toMin = node.toMin;
                    remap.toMax = node.toMax;
                    remap.clamp = node.clamp;
                    steps.Add(remap);
                    break;
                default:
                    EmitCombination(node, steps, addressOf);
                    break;
            }
        }

        private static void EmitCombination(Node node, List<HVRVixxyAggregatorStep> steps, Func<Name, string> addressOf)
        {
            var operation = node.kind == Kind.Boolean ? node.operation
                : node.kind == Kind.Add ? HVRVixxyAggregatorOperation.Add
                : node.kind == Kind.Subtract ? HVRVixxyAggregatorOperation.Subtract
                : node.kind == Kind.Divide ? HVRVixxyAggregatorOperation.Divide
                : node.kind == Kind.Repeat ? HVRVixxyAggregatorOperation.Repeat
                : HVRVixxyAggregatorOperation.Multiply;
            if (node.b.IsOperand)
            {
                Emit(node.a, steps, addressOf);
                EmitOperand(operation, node.b, steps, addressOf, node.whenUndefined);
                return;
            }

            // The side which is calculated first is used through its line. If they can be swapped, it is the first one, so that the
            // steps are in the order of the formula, and are written in that order again. Otherwise, it has to be the second one.
            var canSwap = OrderDoesNotMatter(operation);
            Emit(canSwap ? node.a : node.b, steps, addressOf);
            var line = steps.Count - 1;
            Emit(canSwap ? node.b : node.a, steps, addressOf);
            var step = HVRVixxyAggregatorStep.New(operation);
            step.operand = HVRVixxyAggregatorOperandKind.Line;
            step.line = line;
            step.whenUndefined = node.whenUndefined;
            steps.Add(step);
        }

        private static bool OrderDoesNotMatter(HVRVixxyAggregatorOperation operation) => operation is HVRVixxyAggregatorOperation.Add or HVRVixxyAggregatorOperation.Multiply
            or HVRVixxyAggregatorOperation.And or HVRVixxyAggregatorOperation.Or or HVRVixxyAggregatorOperation.Xor;

        private static void EmitOperand(HVRVixxyAggregatorOperation operation, Node node, List<HVRVixxyAggregatorStep> steps, Func<Name, string> addressOf, float whenUndefined = 0f)
        {
            var step = HVRVixxyAggregatorStep.New(operation);
            step.whenUndefined = whenUndefined;
            if (node.kind == Kind.Number)
            {
                step.operand = HVRVixxyAggregatorOperandKind.Number;
                step.number = node.number;
            }
            else
            {
                step.operand = HVRVixxyAggregatorOperandKind.Variable;
                step.address = new HVRAddressSelector { path = addressOf(node.name) };
            }
            steps.Add(step);
        }

        // ---------- from steps to text ----------

        private const int MaximumWrittenLength = 2000;

        private readonly struct Written
        {
            internal readonly string text;
            internal readonly Strength strength;

            internal Written(string text, Strength strength)
            {
                this.text = text;
                this.strength = strength;
            }

            /// Between brackets if what is around it would be calculated first.
            internal string AtLeast(Strength required) => strength >= required ? text : $"({text})";
        }

        private enum Strength { Or, Xor, And, Not, Comparison, Addition, Multiplication, Single }

        /// Writes the steps as a formula. nameOf gives how an address is written. The shape of the curves is not part of the text.
        /// Returns null when it would be too long: using the result of an earlier line writes all of that line again.
        internal static string FromSteps(HVRVixxyAggregatorStep[] steps, Func<string, string> nameOf)
        {
            var lines = new Written[steps.Length];
            var value = new Written("0", Strength.Single);
            for (var i = 0; i < steps.Length; i++)
            {
                var step = steps[i];
                var operand = step.HasOperand ? OperandText(steps, i, lines, nameOf) : default;
                // The order does not matter for these: an earlier line is written first, as this is how the formula was probably typed
                if (step.operand == HVRVixxyAggregatorOperandKind.Line && OrderDoesNotMatter(step.operation)) (value, operand) = (operand, value);
                switch (step.operation)
                {
                    case HVRVixxyAggregatorOperation.Start:
                        value = operand;
                        break;
                    case HVRVixxyAggregatorOperation.Add:
                        value = new Written($"{value.AtLeast(Strength.Addition)} + {operand.AtLeast(Strength.Multiplication)}", Strength.Addition);
                        break;
                    case HVRVixxyAggregatorOperation.Subtract:
                        value = new Written($"{value.AtLeast(Strength.Addition)} - {operand.AtLeast(Strength.Multiplication)}", Strength.Addition);
                        break;
                    case HVRVixxyAggregatorOperation.Multiply when step.operand == HVRVixxyAggregatorOperandKind.Number && step.number == -1f:
                        value = new Written($"-{value.AtLeast(Strength.Single)}", Strength.Multiplication);
                        break;
                    case HVRVixxyAggregatorOperation.Multiply:
                        value = new Written($"{value.AtLeast(Strength.Multiplication)} * {operand.AtLeast(Strength.Single)}", Strength.Multiplication);
                        break;
                    case HVRVixxyAggregatorOperation.Divide when step.whenUndefined == 0f:
                        value = new Written($"{value.AtLeast(Strength.Multiplication)} / {operand.AtLeast(Strength.Single)}", Strength.Multiplication);
                        break;
                    case HVRVixxyAggregatorOperation.Divide:
                        value = new Written($"{FunctionDivide}({value.text}, {operand.text}, {NumberText(step.whenUndefined)})", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.Repeat:
                        value = new Written($"{FunctionRepeat}({value.text}, {operand.text})", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.Absolute:
                        value = new Written($"|{value.text}|", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.Remap:
                        var function = step.clamp ? FunctionRemapClamped : FunctionRemap;
                        value = new Written($"{function}({value.text}, {NumberText(step.fromMin)}, {NumberText(step.fromMax)}, {NumberText(step.toMin)}, {NumberText(step.toMax)})", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.Ceil:
                        value = new Written($"{FunctionCeil}({value.text})", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.Floor:
                        value = new Written($"{FunctionFloor}({value.text})", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.Round:
                        value = new Written($"{FunctionRound}({value.text})", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.Curve:
                        value = new Written($"{FunctionCurve}({value.text})", Strength.Single);
                        break;
                    case HVRVixxyAggregatorOperation.GreaterThan:
                    case HVRVixxyAggregatorOperation.LessThan:
                    case HVRVixxyAggregatorOperation.GreaterOrEqual:
                    case HVRVixxyAggregatorOperation.LessOrEqual:
                        var symbol = step.operation == HVRVixxyAggregatorOperation.GreaterThan ? ">" : step.operation == HVRVixxyAggregatorOperation.LessThan ? "<"
                            : step.operation == HVRVixxyAggregatorOperation.GreaterOrEqual ? ">=" : "<=";
                        value = new Written($"{value.AtLeast(Strength.Addition)} {symbol} {operand.AtLeast(Strength.Addition)}", Strength.Comparison);
                        break;
                    case HVRVixxyAggregatorOperation.Not:
                        value = new Written($"{WordNot} {value.AtLeast(Strength.Comparison)}", Strength.Not);
                        break;
                    case HVRVixxyAggregatorOperation.And:
                        value = new Written($"{value.AtLeast(Strength.And)} {WordAnd} {operand.AtLeast(Strength.Not)}", Strength.And);
                        break;
                    case HVRVixxyAggregatorOperation.Xor:
                        value = new Written($"{value.AtLeast(Strength.Xor)} {WordXor} {operand.AtLeast(Strength.And)}", Strength.Xor);
                        break;
                    case HVRVixxyAggregatorOperation.Or:
                        value = new Written($"{value.AtLeast(Strength.Or)} {WordOr} {operand.AtLeast(Strength.Xor)}", Strength.Or);
                        break;
                    default:
                        foreach (var (name, operation) in Trigonometry)
                        {
                            if (operation != step.operation) continue;
                            var whenUndefined = step.CanBeUndefined && step.whenUndefined != 0f ? $", {NumberText(step.whenUndefined)}" : "";
                            value = new Written($"{name}({value.text}{whenUndefined})", Strength.Single);
                            break;
                        }
                        break;
                }
                if (value.text.Length > MaximumWrittenLength) return null;
                lines[i] = value;
            }
            return value.text;
        }

        private static Written OperandText(HVRVixxyAggregatorStep[] steps, int index, Written[] lines, Func<string, string> nameOf)
        {
            var step = steps[index];
            switch (step.operand)
            {
                case HVRVixxyAggregatorOperandKind.Number: return new Written(NumberText(step.number), Strength.Single);
                case HVRVixxyAggregatorOperandKind.Line when step.line >= 0 && step.line < index: return lines[step.line];
                case HVRVixxyAggregatorOperandKind.Variable when step.address.TryResolvePath(out var address): return new Written(nameOf(address), Strength.Single);
                default: return new Written("0", Strength.Single); // It counts as 0
            }
        }

        private static string NumberText(float number)
        {
            var text = number.ToString("R", CultureInfo.InvariantCulture);
            if (!text.Contains("E")) return text;

            // Formulas have no exponents, such as 1E-05
            var withoutExponent = "0." + new string('#', 45);
            return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) && exact != 0m
                ? exact.ToString(withoutExponent, CultureInfo.InvariantCulture)
                : ((double)number).ToString(withoutExponent, CultureInfo.InvariantCulture);
        }

        /// True if that text can be used in a formula without quotes.
        internal static bool IsBareName(string text)
        {
            if (string.IsNullOrEmpty(text) || !IsNameStart(text[0])) return false;
            foreach (var c in text) if (!IsNamePart(c)) return false;
            return !IsReserved(text);
        }

        private static bool IsReserved(string text)
        {
            foreach (var word in new[] { WordAnd, WordOr, WordXor, WordNot }) if (text.Equals(word, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ---------- rewriting ----------

        /// The text with every occurrence of that name replaced by an exact address, between quotes if necessary.
        internal static string ReplaceName(string text, Name name, string address)
        {
            var result = new StringBuilder();
            var position = 0;
            while (position < text.Length)
            {
                var start = position;
                if (text[position] == '"')
                {
                    var end = text.IndexOf('"', position + 1);
                    position = end < 0 ? text.Length : end + 1;
                    var isIt = name.quoted && end > 0 && text.Substring(start + 1, end - start - 1) == name.text;
                    result.Append(isIt ? Quoted(address) : text.Substring(start, position - start));
                }
                else if (IsNameStart(text[position]))
                {
                    while (position < text.Length && IsNamePart(text[position])) position++;
                    var word = text.Substring(start, position - start);
                    result.Append(!name.quoted && word == name.text ? Quoted(address) : word);
                }
                else if (IsNamePart(text[position]))
                {
                    while (position < text.Length && IsNamePart(text[position])) position++; // A number
                    result.Append(text, start, position - start);
                }
                else
                {
                    result.Append(text[position]);
                    position++;
                }
            }
            return result.ToString();
        }

        /// How an address is written in a formula so that it means exactly that address.
        internal static string Quoted(string address) => $"\"{address}\"";
    }
}
