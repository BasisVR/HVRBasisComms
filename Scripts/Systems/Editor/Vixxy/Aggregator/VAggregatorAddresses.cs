using System;
using System.Collections.Generic;
using System.Linq;
using HVR.Basis.Comms;
using UnityEngine;

namespace HVR.Vixxy.Editor
{
    internal enum VAddressSource
    {
        FaceTracking,
        System,
        Measure,
        Aggregator,
        /// A control which something else drives, such as a menu item.
        Control
    }

    internal class VKnownAddress
    {
        internal string address;
        /// What the address is called in a formula: the last part of it.
        internal string shortName;
        internal VAddressSource source;
        internal HVRMeasure measure;
        internal HVRVixxyAggregatorVariable aggregator;
        internal HVRVixxyControl control;
        /// For controls: a menu item writes to that address.
        internal bool hasMenu;
    }

    /// What a name typed in a formula refers to.
    internal class VResolvedName
    {
        internal VAggregatorFormula.Name name;
        /// The address used in the steps. Null if the name fits several addresses.
        internal string address;
        internal bool isKnown;
        /// When the name fits several addresses, all of these. When it is unknown, the closest ones, if any.
        internal List<string> suggestions = new();
        internal bool IsAmbiguous => address == null;
    }

    /// The addresses which can be used by an aggregator: those that always exist, and those of the avatar it is in.
    internal class VAggregatorAddresses
    {
        internal const string FaceTrackingPrefix = "FT/v2/";
        private const int MaximumSuggestions = 5;

        /// Differences between two sides. The other face tracking values go from 0 to 1.
        private static readonly HashSet<string> SignedFaceTracking = new()
        {
            "EyeLeftX", "EyeRightX", "EyeX", "EyeY", "JawX", "JawZ", "CheekPuffSuck", "CheekPuffSuckLeft", "CheekPuffSuckRight",
            "MouthX", "MouthUpperX", "MouthLowerX", "SmileFrown", "SmileFrownLeft", "SmileFrownRight", "SmileSad", "SmileSadLeft", "SmileSadRight",
            "TongueX", "TongueY", "TongueArchY", "TongueShape", "BrowExpression", "BrowExpressionLeft", "BrowExpressionRight"
        };

        internal readonly List<VKnownAddress> Known = new();
        internal readonly List<HVRVixxyAggregatorVariable> Aggregators = new();
        internal readonly List<HVRVixxyControl> Controls = new();
        internal readonly List<HVRVixxyMenuItem> MenuItems = new();

        private readonly Dictionary<HVRVixxyAggregatorVariable, HVRVixxyAggregator> _componentOf = new();
        private readonly List<HVRMeasure> _measures = new();

        /// Looks for everything in the avatar which has that component.
        internal static VAggregatorAddresses Of(HVRVixxyAggregator component)
        {
            var avatar = HVRCommsUtil.GetAvatar(component);
            var result = new VAggregatorAddresses();
            foreach (var transform in HVR_EditorHelpers.CollectAllNonEditorOnlyTransforms(avatar != null ? avatar.transform : component.transform.root))
            {
                foreach (var aggregator in transform.GetComponents<HVRVixxyAggregator>())
                {
                    foreach (var variable in aggregator.variables)
                    {
                        result.Aggregators.Add(variable);
                        result._componentOf[variable] = aggregator;
                    }
                }
                result.Controls.AddRange(transform.GetComponents<HVRVixxyControl>());
                result.MenuItems.AddRange(transform.GetComponents<HVRVixxyMenuItem>());
                result._measures.AddRange(transform.GetComponents<HVRMeasure>());
            }
            result.FindKnown(null);
            return result;
        }

        /// The same, for that value: its output is left out, as it does not use its own result.
        internal VAggregatorAddresses For(HVRVixxyAggregatorVariable my)
        {
            var result = new VAggregatorAddresses();
            result.Aggregators.AddRange(Aggregators);
            result.Controls.AddRange(Controls);
            result.MenuItems.AddRange(MenuItems);
            result._measures.AddRange(_measures);
            foreach (var pair in _componentOf) result._componentOf.Add(pair.Key, pair.Value);
            result.FindKnown(my);
            return result;
        }

        internal HVRVixxyAggregator ComponentOf(HVRVixxyAggregatorVariable variable) => _componentOf[variable];

        private void FindKnown(HVRVixxyAggregatorVariable my)
        {
            foreach (var name in VAddressSelection.FaceTracking.Concat(VAddressSelection.EyeTracking).Distinct())
            {
                Known.Add(new VKnownAddress { address = FaceTrackingPrefix + name, shortName = name, source = VAddressSource.FaceTracking });
            }
            foreach (var system in HVRAddress.System.All())
            {
                Known.Add(new VKnownAddress { address = system.address, shortName = ShortNameOf(system.address), source = VAddressSource.System });
            }
            foreach (var measure in _measures)
            {
                foreach (var address in HVR_VixxyUtil.FindAllMeasurementAddresses(new List<HVRMeasure> { measure }))
                {
                    AddIfNew(new VKnownAddress { address = address, source = VAddressSource.Measure, measure = measure });
                }
            }
            foreach (var aggregator in Aggregators)
            {
                if (aggregator != my && aggregator.output.TryResolvePath(out var address)) AddIfNew(new VKnownAddress { address = address, source = VAddressSource.Aggregator, aggregator = aggregator });
            }
            var myOutput = my != null && my.output.TryResolvePath(out var path) ? path : null;
            foreach (var control in Controls)
            {
                if (!control.address.TryResolvePath(out var address) || address == myOutput) continue;
                var hasMenu = MenusOf(control).Any();
                AddIfNew(new VKnownAddress { address = address, source = VAddressSource.Control, control = control, hasMenu = hasMenu });
                // Several controls may share an address, only one of them needs a menu
                if (hasMenu && Find(address) is { source: VAddressSource.Control } known) known.hasMenu = true;
            }
        }

        private void AddIfNew(VKnownAddress known)
        {
            if (Find(known.address) != null) return;
            known.shortName = ShortNameOf(known.address);
            Known.Add(known);
        }

        private static string ShortNameOf(string address) => address.Substring(address.LastIndexOf('/') + 1);

        internal VKnownAddress Find(string address)
        {
            foreach (var known in Known) if (known.address == address) return known;
            return null;
        }

        /// An address named like that object, which nothing in the avatar has yet.
        internal string NewAddressFor(string objectName)
        {
            // These two have a meaning in formulas
            var name = objectName.Replace('/', '_').Replace('"', '_').Trim();
            if (name == "") name = "Value";
            var address = name;
            bool IsTaken() => HVRAddress.IsSystemAddressName(address) || Known.Any(known =>
                known.address.Equals(address, StringComparison.OrdinalIgnoreCase) || known.shortName.Equals(address, StringComparison.OrdinalIgnoreCase));
            for (var number = 2; IsTaken(); number++) address = $"{name} {number}";
            return address;
        }

        internal IEnumerable<HVRVixxyMenuItem> MenusOf(HVRVixxyControl control)
        {
            return MenuItems.Where(menu => menu.TryResolveActualControl(out var actual) && actual == control);
        }

        // ---------- names ----------

        internal VResolvedName Resolve(VAggregatorFormula.Name name)
        {
            var result = new VResolvedName { name = name };
            if (name.quoted)
            {
                result.address = name.text;
                result.isKnown = Find(name.text) != null;
                return result;
            }

            // From the most to the least exact
            var matches = Known.Where(known => known.address == name.text).ToList();
            if (matches.Count == 0) matches = Known.Where(known => known.shortName == name.text).ToList();
            if (matches.Count == 0)
            {
                matches = Known.Where(known => known.address.Equals(name.text, StringComparison.OrdinalIgnoreCase)
                                               || known.shortName.Equals(name.text, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (matches.Count == 1)
            {
                result.address = matches[0].address;
                result.isKnown = true;
            }
            else if (matches.Count > 1)
            {
                result.suggestions = matches.Select(known => known.address).ToList();
            }
            else
            {
                result.address = name.text;
                result.suggestions = ClosestTo(name.text);
            }
            return result;
        }

        /// The shortest way to write that address in a formula: its last part if this means no other address.
        internal string NameOf(string address)
        {
            foreach (var text in new[] { ShortNameOf(address), address })
            {
                if (VAggregatorFormula.IsBareName(text) && Resolve(new VAggregatorFormula.Name(text, false)).address == address) return text;
            }
            return VAggregatorFormula.Quoted(address);
        }

        /// The known names which contain all the words of that name (MouthLeft: MouthSmileLeft), or which are nearly written the same.
        private List<string> ClosestTo(string typed)
        {
            var words = WordsOf(ShortNameOf(typed));
            return Known
                .Select(known =>
                {
                    var hasAllWords = words.Count > 1 && words.All(word => WordsOf(known.shortName).Contains(word));
                    var distance = Distance(ShortNameOf(typed).ToLowerInvariant(), known.shortName.ToLowerInvariant());
                    return (known.address, distance, isClose: hasAllWords || distance <= Mathf.Max(1, known.shortName.Length / 4) && known.shortName.Length > 3);
                })
                .Where(candidate => candidate.isClose)
                .OrderBy(candidate => candidate.distance)
                .Take(MaximumSuggestions)
                .Select(candidate => candidate.address)
                .ToList();
        }

        private static List<string> WordsOf(string name)
        {
            var words = new List<string>();
            var start = 0;
            for (var i = 1; i <= name.Length; i++)
            {
                if (i < name.Length && !char.IsUpper(name[i]) && char.IsLetterOrDigit(name[i])) continue;
                var word = name.Substring(start, i - start).Trim('_', '-', ' ', '.').ToLowerInvariant();
                if (word.Length > 0) words.Add(word);
                start = i;
            }
            return words;
        }

        /// Number of letters to add, remove or change to go from one to the other.
        private static int Distance(string a, string b)
        {
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (var j = 0; j <= b.Length; j++) previous[j] = j;
            for (var i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var change = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                    current[j] = Mathf.Min(change, Mathf.Min(previous[j], current[j - 1]) + 1);
                }
                (previous, current) = (current, previous);
            }
            return previous[b.Length];
        }

        // ---------- ranges ----------

        /// True if the wearer sends that input to the others, so its range has to be known.
        internal bool IsNetworked(string address)
        {
            if (HVRAddress.IsSystemAddressName(address)) return false;
            var known = Find(address);
            return known == null || known.source != VAddressSource.Measure && known.source != VAddressSource.Aggregator;
        }

        /// The range that an input most likely has. Other than for networked inputs, this is only used to show the range of the result.
        internal HVRVixxyAggregatorInputRange UsualRangeOf(string address) => UsualRangeOf(address, new HashSet<string>());

        private HVRVixxyAggregatorInputRange UsualRangeOf(string address, HashSet<string> visited)
        {
            var range = new HVRVixxyAggregatorInputRange { address = address, min = 0f, max = 1f };
            if (address.StartsWith(FaceTrackingPrefix, StringComparison.Ordinal) && SignedFaceTracking.Contains(address.Substring(FaceTrackingPrefix.Length))) range.min = -1f;

            var known = Find(address);
            if (known == null || !visited.Add(address)) return range;
            switch (known.source)
            {
                case VAddressSource.Aggregator:
                    var last = RangeOfResult(known.aggregator, visited);
                    range.min = last.x;
                    range.max = last.y;
                    break;
                case VAddressSource.Measure when known.measure.valueAddress.address.TryResolvePath(out var valuePath) && valuePath == address:
                    range.min = Mathf.Min(known.measure.remapTo.x, known.measure.remapTo.y);
                    range.max = Mathf.Max(known.measure.remapTo.x, known.measure.remapTo.y);
                    break;
                case VAddressSource.Control when known.control.choices is { Length: > 0 }:
                    range.min = known.control.choices.Min(choice => choice.value);
                    range.max = known.control.choices.Max(choice => choice.value);
                    break;
            }
            visited.Remove(address);
            return range;
        }

        /// The range of an input of that aggregator: the one chosen by the user if it is networked, otherwise the one it has.
        internal HVRVixxyAggregatorInputRange RangeOf(HVRVixxyAggregatorVariable aggregator, string address) => RangeOf(aggregator, address, new HashSet<string>());

        private HVRVixxyAggregatorInputRange RangeOf(HVRVixxyAggregatorVariable aggregator, string address, HashSet<string> visited)
        {
            return IsNetworked(address) ? HVRVixxyAggregatorInputRange.Find(aggregator.inputRanges, address) : UsualRangeOf(address, visited);
        }

        private Vector2 RangeOfResult(HVRVixxyAggregatorVariable aggregator, HashSet<string> visited)
        {
            if (aggregator.steps.Length == 0) return Vector2.zero;
            return RangesOfLines(aggregator, visited)[aggregator.steps.Length - 1];
        }

        /// The lowest and highest value of the part of the curve which is used. This looks at many places of it, and at its points.
        private static Vector2 RangeOfCurve(AnimationCurve curve, Vector2 used)
        {
            const int places = 100;
            // Before its first point and after its last one, a curve keeps the same value or repeats itself
            if (float.IsInfinity(used.x)) used.x = Mathf.Min(curve[0].time, used.y);
            if (float.IsInfinity(used.y)) used.y = Mathf.Max(curve[curve.length - 1].time, used.x);
            var first = curve.Evaluate(used.x);
            var result = new Vector2(first, first);
            void Include(float position)
            {
                var value = curve.Evaluate(position);
                result = new Vector2(Mathf.Min(result.x, value), Mathf.Max(result.y, value));
            }
            for (var i = 1; i <= places; i++) Include(Mathf.Lerp(used.x, used.y, i / (float)places));
            for (var i = 0; i < curve.length; i++)
            {
                var position = curve[i].time;
                if (position > used.x && position < used.y) Include(position);
            }
            return result;
        }

        internal static bool IsFinite(Vector2 range) => !float.IsInfinity(range.x) && !float.IsInfinity(range.y);

        /// Zero times anything is zero, as an infinite end only means that there is no limit.
        private static float Product(float a, float b) => a == 0f || b == 0f ? 0f : a * b;
        private static float Quotient(float a, float b) => float.IsInfinity(b) ? 0f : a / b;

        private static Vector2 RangeOf(float a, float b, float c, float d) => new Vector2(Mathf.Min(Mathf.Min(a, b), Mathf.Min(c, d)), Mathf.Max(Mathf.Max(a, b), Mathf.Max(c, d)));

        /// Dividing by something which can be close to zero has no limit.
        private static Vector2 RangeOfDivision(Vector2 value, Vector2 divisor, float whenUndefined)
        {
            if (divisor.x > 0f || divisor.y < 0f)
            {
                return RangeOf(Quotient(value.x, divisor.x), Quotient(value.x, divisor.y), Quotient(value.y, divisor.x), Quotient(value.y, divisor.y));
            }

            var result = new Vector2(whenUndefined, whenUndefined);
            void Include(float low, float high) => result = new Vector2(Mathf.Min(result.x, low), Mathf.Max(result.y, high));
            if (divisor.y > 0f)
            {
                Include(value.x < 0f ? float.NegativeInfinity : Quotient(value.x, divisor.y), value.y > 0f ? float.PositiveInfinity : Quotient(value.y, divisor.y));
            }
            if (divisor.x < 0f)
            {
                Include(value.y > 0f ? float.NegativeInfinity : Quotient(value.y, divisor.x), value.x < 0f ? float.PositiveInfinity : Quotient(value.x, divisor.x));
            }
            return result;
        }

        /// From 0 to the longest length, unless the value never leaves the same repetition.
        private static Vector2 RangeOfRepeat(Vector2 value, Vector2 length)
        {
            var longest = Mathf.Max(Mathf.Abs(length.x), Mathf.Abs(length.y));
            var isSameRepetition = length.x == length.y && longest > 0f && Mathf.Floor(value.x / longest) == Mathf.Floor(value.y / longest);
            if (isSameRepetition) return new Vector2(HVRVixxyAggregatorBake.Repeat(value.x, longest), HVRVixxyAggregatorBake.Repeat(value.y, longest));
            // Above zero, repeating never gives more than the value
            return new Vector2(0f, value.x >= 0f ? Mathf.Min(longest, value.y) : longest);
        }

        /// 0 or 1 when it is always the same result, otherwise 0 to 1.
        private static Vector2 RangeOfBoolean(HVRVixxyAggregatorOperation operation, Vector2 value, Vector2 operand)
        {
            switch (operation)
            {
                case HVRVixxyAggregatorOperation.GreaterThan: return new Vector2(value.x > operand.y ? 1f : 0f, value.y > operand.x ? 1f : 0f);
                case HVRVixxyAggregatorOperation.GreaterOrEqual: return new Vector2(value.x >= operand.y ? 1f : 0f, value.y >= operand.x ? 1f : 0f);
                case HVRVixxyAggregatorOperation.LessThan: return new Vector2(value.y < operand.x ? 1f : 0f, value.x < operand.y ? 1f : 0f);
                case HVRVixxyAggregatorOperation.LessOrEqual: return new Vector2(value.y <= operand.x ? 1f : 0f, value.x <= operand.y ? 1f : 0f);
            }

            bool CanBe(Vector2 range, float truth) => truth == 1f ? range.x != 0f || range.y != 0f : range.x <= 0f && range.y >= 0f;
            var result = new Vector2(1f, 0f);
            foreach (var a in new[] { 0f, 1f })
            {
                foreach (var b in new[] { 0f, 1f })
                {
                    if (!CanBe(value, a) || !CanBe(operand, b)) continue;
                    var each = HVRVixxyAggregatorBake.Boolean(operation, a, b);
                    result = new Vector2(Mathf.Min(result.x, each), Mathf.Max(result.y, each));
                }
            }
            return result;
        }

        /// Cos and Sin go up and down every full turn. They are highest at highestAt, and lowest half a turn later.
        private static Vector2 RangeOfWave(Vector2 angles, Func<float, float> wave, double highestAt)
        {
            if (!IsFinite(angles)) return new Vector2(-1f, 1f);
            float start = wave(angles.x), end = wave(angles.y);
            return new Vector2(
                Includes(angles, highestAt + Math.PI, 2 * Math.PI) ? -1f : Mathf.Min(start, end),
                Includes(angles, highestAt, 2 * Math.PI) ? 1f : Mathf.Max(start, end));
        }

        /// Tan is the furthest from zero around a quarter turn, and every half turn from there. It has no result when too close to it.
        private static Vector2 RangeOfTan(Vector2 angles, float whenUndefined)
        {
            const float furthest = 1f / HVRVixxyAggregatorBake.TanTolerance;
            if (!IsFinite(angles) || Includes(angles, Math.PI / 2, Math.PI)) return RangeOf(-furthest, furthest, whenUndefined, whenUndefined);
            float start = HVRVixxyAggregatorBake.Tan(angles.x, whenUndefined), end = HVRVixxyAggregatorBake.Tan(angles.y, whenUndefined);
            // An end which is almost at a quarter turn, without reaching it
            var low = Mathf.Abs(Mathf.Cos(angles.x)) < HVRVixxyAggregatorBake.TanTolerance ? -furthest : start;
            var high = Mathf.Abs(Mathf.Cos(angles.y)) < HVRVixxyAggregatorBake.TanTolerance ? furthest : end;
            return RangeOf(start, end, low, high);
        }

        /// True if the range has that position, or one which is any number of periods away from it.
        private static bool Includes(Vector2 range, double position, double period) => position + Math.Ceiling((range.x - position) / period) * period <= range.y;

        /// Acos and Asin only go up or only go down, but have no result outside -1 to 1.
        private static Vector2 RangeOfInverse(Vector2 value, Func<float, float> inverse, float whenUndefined)
        {
            var low = HVRVixxyAggregatorBake.NearOne(value.x);
            var high = HVRVixxyAggregatorBake.NearOne(value.y);
            if (low > 1f || high < -1f) return new Vector2(whenUndefined, whenUndefined);
            float start = inverse(Mathf.Max(low, -1f)), end = inverse(Mathf.Min(high, 1f));
            return low < -1f || high > 1f ? RangeOf(start, end, whenUndefined, whenUndefined) : RangeOf(start, end, start, end);
        }

        /// The lowest and highest value after each step (x is the lowest). They are infinite where there is no limit.
        internal Vector2[] RangesOfLines(HVRVixxyAggregatorVariable aggregator) => RangesOfLines(aggregator, new HashSet<string>());

        private Vector2[] RangesOfLines(HVRVixxyAggregatorVariable aggregator, HashSet<string> visited)
        {
            var steps = aggregator.steps;
            var lines = new Vector2[steps.Length];
            var value = Vector2.zero;
            for (var i = 0; i < steps.Length; i++)
            {
                var step = steps[i];
                var operand = Vector2.zero;
                if (step.HasOperand)
                {
                    if (step.operand == HVRVixxyAggregatorOperandKind.Number) operand = new Vector2(step.number, step.number);
                    else if (step.operand == HVRVixxyAggregatorOperandKind.Line) operand = step.line >= 0 && step.line < i ? lines[step.line] : Vector2.zero;
                    else if (step.address.TryResolvePath(out var address))
                    {
                        var range = RangeOf(aggregator, address, visited);
                        operand = new Vector2(range.min, range.max);
                    }
                }

                switch (step.operation)
                {
                    case HVRVixxyAggregatorOperation.Start: value = operand; break;
                    case HVRVixxyAggregatorOperation.Add: value += operand; break;
                    case HVRVixxyAggregatorOperation.Subtract: value = new Vector2(value.x - operand.y, value.y - operand.x); break;
                    case HVRVixxyAggregatorOperation.Multiply:
                        value = RangeOf(Product(value.x, operand.x), Product(value.x, operand.y), Product(value.y, operand.x), Product(value.y, operand.y));
                        break;
                    case HVRVixxyAggregatorOperation.Divide:
                        value = RangeOfDivision(value, operand, step.whenUndefined);
                        break;
                    case HVRVixxyAggregatorOperation.Repeat: value = RangeOfRepeat(value, operand); break;
                    case HVRVixxyAggregatorOperation.Absolute:
                        var highest = Mathf.Max(Mathf.Abs(value.x), Mathf.Abs(value.y));
                        value = new Vector2(value.x <= 0f && value.y >= 0f ? 0f : Mathf.Min(Mathf.Abs(value.x), Mathf.Abs(value.y)), highest);
                        break;
                    case HVRVixxyAggregatorOperation.Ceil:
                        value = new Vector2(Mathf.Ceil(value.x), Mathf.Ceil(value.y));
                        break;
                    case HVRVixxyAggregatorOperation.Floor:
                        value = new Vector2(Mathf.Floor(value.x), Mathf.Floor(value.y));
                        break;
                    case HVRVixxyAggregatorOperation.Round:
                        value = new Vector2(HVRVixxyAggregatorBake.Round(value.x), HVRVixxyAggregatorBake.Round(value.y));
                        break;
                    case HVRVixxyAggregatorOperation.Cos: value = RangeOfWave(value, Mathf.Cos, 0); break;
                    case HVRVixxyAggregatorOperation.Sin: value = RangeOfWave(value, Mathf.Sin, Math.PI / 2); break;
                    case HVRVixxyAggregatorOperation.Tan: value = RangeOfTan(value, step.whenUndefined); break;
                    case HVRVixxyAggregatorOperation.Acos: value = RangeOfInverse(value, Mathf.Acos, step.whenUndefined); break;
                    case HVRVixxyAggregatorOperation.Asin: value = RangeOfInverse(value, Mathf.Asin, step.whenUndefined); break;
                    case HVRVixxyAggregatorOperation.Atan: value = new Vector2(Mathf.Atan(value.x), Mathf.Atan(value.y)); break;
                    case HVRVixxyAggregatorOperation.Remap:
                        var start = HVRVixxyAggregatorBake.Remap(value.x, step.fromMin, step.fromMax, step.toMin, step.toMax, step.clamp);
                        var end = HVRVixxyAggregatorBake.Remap(value.y, step.fromMin, step.fromMax, step.toMin, step.toMax, step.clamp);
                        // Without a limit, going from a number to the same number
                        if (float.IsNaN(start)) start = step.toMin;
                        if (float.IsNaN(end)) end = step.toMin;
                        value = new Vector2(Mathf.Min(start, end), Mathf.Max(start, end));
                        break;
                    case HVRVixxyAggregatorOperation.Curve when step.HasCurve:
                        value = RangeOfCurve(step.curve, value);
                        break;
                    default:
                        if (step.IsBoolean) value = RangeOfBoolean(step.operation, value, operand);
                        break;
                }
                lines[i] = value;
            }
            return lines;
        }
    }
}
