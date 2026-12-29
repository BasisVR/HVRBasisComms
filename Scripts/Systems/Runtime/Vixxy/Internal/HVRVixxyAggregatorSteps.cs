using System;
using System.Collections.Generic;
using HVR.Basis.Comms;
using UnityEngine;

namespace HVR.Vixxy
{
    // The numbers of these enums are saved in avatars.
    internal enum HVRVixxyAggregatorOperation
    {
        /// Replaces the value with the operand. The first step is normally this one; a later one begins another part of the calculation.
        Start = 0,
        Add = 1,
        Subtract = 2,
        Multiply = 3,
        Absolute = 4,
        Remap = 5,
        Curve = 6,
        Divide = 7,
        Ceil = 8,
        Floor = 9,
        /// Halves go away from zero: 0.5 gives 1, and -0.5 gives -1.
        Round = 10,
        // Angles are in radians
        Cos = 11,
        Sin = 12,
        Tan = 13,
        Acos = 14,
        Asin = 15,
        Atan = 16,
        /// Floored modulo: goes from 0 to the operand, then starts again from 0. Also below zero: repeating -0.25 by 1 gives 0.75.
        Repeat = 17,
        // The result of these is 1 when true, and 0 when false
        GreaterThan = 18,
        LessThan = 19,
        GreaterOrEqual = 20,
        LessOrEqual = 21,
        // For these, any value other than 0 counts as true
        And = 22,
        Or = 23,
        Not = 24,
        Xor = 25
    }

    internal enum HVRVixxyAggregatorOperandKind
    {
        Variable = 0,
        Number = 1,
        /// The result of an earlier step.
        Line = 2
    }

    /// One line of the calculation.
    [Serializable]
    internal struct HVRVixxyAggregatorStep
    {
        public HVRVixxyAggregatorOperation operation;

        // Used when HasOperand
        public HVRVixxyAggregatorOperandKind operand;
        public HVRAddressSelector address;
        public float number;
        /// Index of an earlier step. The inspector shows it as a line number, which starts from 1.
        public int line;

        // Divide, Tan, Acos, Asin
        /// The result when the operation has none: dividing by zero, a quarter turn for Tan, or a value outside -1 to 1 for Acos and Asin.
        public float whenUndefined;

        // Remap
        public float fromMin;
        public float fromMax;
        public float toMin;
        public float toMax;
        public bool clamp;

        // Curve
        public AnimationCurve curve;

        public readonly bool HasOperand => operation is HVRVixxyAggregatorOperation.Start or HVRVixxyAggregatorOperation.Add or HVRVixxyAggregatorOperation.Subtract or HVRVixxyAggregatorOperation.Multiply or HVRVixxyAggregatorOperation.Divide or HVRVixxyAggregatorOperation.Repeat
            || IsBoolean && operation != HVRVixxyAggregatorOperation.Not;
        /// True if the result is only 1 or 0, for true or false.
        public readonly bool IsBoolean => operation is HVRVixxyAggregatorOperation.GreaterThan or HVRVixxyAggregatorOperation.LessThan or HVRVixxyAggregatorOperation.GreaterOrEqual or HVRVixxyAggregatorOperation.LessOrEqual
            or HVRVixxyAggregatorOperation.And or HVRVixxyAggregatorOperation.Or or HVRVixxyAggregatorOperation.Not or HVRVixxyAggregatorOperation.Xor;
        /// True if some values have no result with this operation, in which case whenUndefined is used.
        public readonly bool CanBeUndefined => operation is HVRVixxyAggregatorOperation.Divide or HVRVixxyAggregatorOperation.Tan or HVRVixxyAggregatorOperation.Acos or HVRVixxyAggregatorOperation.Asin;
        public readonly bool HasCurve => curve != null && curve.length > 0;

        public static HVRVixxyAggregatorStep New(HVRVixxyAggregatorOperation operation)
        {
            return new HVRVixxyAggregatorStep { operation = operation, fromMax = 1f, toMax = 1f, clamp = true };
        }
    }

    /// The range of an input, used to send it over the network, and whether it is sent.
    [Serializable]
    internal struct HVRVixxyAggregatorInputRange
    {
        public string address;
        public float min;
        public float max;
        /// True when this does not need the input to be sent. It still is when something else needs it to be.
        public bool notSynced;

        /// The range of that address, or 0 to 1 if there is none.
        public static HVRVixxyAggregatorInputRange Find(HVRVixxyAggregatorInputRange[] ranges, string address)
        {
            foreach (var range in ranges)
            {
                if (range.address != address) continue;
                return new HVRVixxyAggregatorInputRange { address = address, min = Mathf.Min(range.min, range.max), max = Mathf.Max(range.min, range.max), notSynced = range.notSynced };
            }
            return new HVRVixxyAggregatorInputRange { address = address, min = 0f, max = 1f };
        }
    }

    /// One result of the component: what is calculated, and the address which receives it.
    [Serializable]
    internal class HVRVixxyAggregatorVariable
    {
        public HVRVixxyAggregatorStep[] steps = { HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Start) };
        public HVRAddressSelector output;
        /// The ranges of the inputs. An input which is not listed goes from 0 to 1.
        public HVRVixxyAggregatorInputRange[] inputRanges = Array.Empty<HVRVixxyAggregatorInputRange>();

        // Used by the inspector to generate the steps. The runtime only uses the steps.
        public string formula = "";
        public bool formulaFrozen;
    }

    /// Steps made ready to be calculated many times: the addresses are replaced with the index of an input.
    internal class HVRVixxyAggregatorBake
    {
        /// The addresses, each of them once, in the order they appear.
        public string[] inputs;
        private HVRVixxyAggregatorStep[] _steps;
        /// For each step, the index of its input, or -1 if it does not use one.
        private int[] _inputOfStep;
        /// The shortcuts which can be taken before each step: the ones of step i go from _shortcutsOfStep[i] to _shortcutsOfStep[i + 1]. Null if there are none.
        private int[] _shortcutsOfStep;
        private Shortcut[] _shortcuts;

        /// When the operand of that step alone decides its result, such as 0 in a multiplication, the steps before it are not needed.
        private struct Shortcut
        {
            public int step;
            public HVRVixxyAggregatorOperation operation;
        }

        /// Fewer steps than this would not be worth checking the operand.
        private const int FewestStepsToSkip = 2;

        public static HVRVixxyAggregatorBake Of(HVRVixxyAggregatorStep[] steps)
        {
            var inputs = new List<string>();
            var inputOfStep = new int[steps.Length];
            var copy = (HVRVixxyAggregatorStep[])steps.Clone();
            for (var i = 0; i < steps.Length; i++)
            {
                if (!copy[i].HasCurve) copy[i].curve = null; // So that this is not asked every time it is calculated
                inputOfStep[i] = -1;
                if (!steps[i].HasOperand || steps[i].operand != HVRVixxyAggregatorOperandKind.Variable) continue;
                if (!steps[i].address.TryResolvePath(out var path)) continue;

                var index = inputs.IndexOf(path);
                if (index < 0)
                {
                    index = inputs.Count;
                    inputs.Add(path);
                }
                inputOfStep[i] = index;
            }
            var bake = new HVRVixxyAggregatorBake { inputs = inputs.ToArray(), _steps = copy, _inputOfStep = inputOfStep };
            bake.FindShortcuts();
            return bake;
        }

        private void FindShortcuts()
        {
            var shortcuts = new List<Shortcut>[_steps.Length];
            // For each step, the last line before it which is still used by a step after it. That line cannot be skipped.
            var stillUsed = new int[_steps.Length];
            for (var i = 0; i < _steps.Length; i++) stillUsed[i] = -1;
            for (var user = 0; user < _steps.Length; user++)
            {
                if (!UsesLine(user)) continue;
                var line = _steps[user].line;
                for (var i = line + 1; i < user; i++) stillUsed[i] = Math.Max(stillUsed[i], line);
            }

            var count = 0;
            for (var i = 0; i < _steps.Length; i++)
            {
                if (_steps[i].operation is not (HVRVixxyAggregatorOperation.And or HVRVixxyAggregatorOperation.Or or HVRVixxyAggregatorOperation.Multiply)) continue;
                if (_steps[i].operand == HVRVixxyAggregatorOperandKind.Number && !Decides(_steps[i].operation, _steps[i].number)) continue;

                // The operand has to be known before skipping
                var from = Math.Max(stillUsed[i], UsesLine(i) ? _steps[i].line : -1) + 1;
                // A long list of multiplications would check every operand twice: each additional shortcut has to skip more
                var fewest = FewestStepsToSkip * (1 + (from < i && shortcuts[from] != null ? shortcuts[from].Count : 0));
                if (i - from < fewest) continue;
                shortcuts[from] ??= new List<Shortcut>();
                shortcuts[from].Insert(0, new Shortcut { step = i, operation = _steps[i].operation }); // The one which skips the most is first
                count++;
            }
            if (count == 0) return;

            _shortcuts = new Shortcut[count];
            _shortcutsOfStep = new int[_steps.Length + 1];
            var next = 0;
            for (var i = 0; i < _steps.Length; i++)
            {
                _shortcutsOfStep[i] = next;
                if (shortcuts[i] == null) continue;
                foreach (var shortcut in shortcuts[i]) _shortcuts[next++] = shortcut;
            }
            _shortcutsOfStep[_steps.Length] = next;
        }

        private bool UsesLine(int index)
        {
            ref readonly var step = ref _steps[index];
            return step.HasOperand && step.operand == HVRVixxyAggregatorOperandKind.Line && step.line >= 0 && step.line < index;
        }

        /// True if the result is the same whatever the other value is.
        private static bool Decides(HVRVixxyAggregatorOperation operation, float operand) => operation switch
        {
            HVRVixxyAggregatorOperation.Or => IsTrue(operand),
            HVRVixxyAggregatorOperation.And => !IsTrue(operand),
            _ => operand == 0f
        };

        /// Returns the result of the last step. Writes the results of the steps in lineResults. The steps which do not change the result are
        /// skipped, and have no result there, unless everyLine is true.
        public float Evaluate(float[] inputValues, float[] lineResults, bool everyLine = false)
        {
            var canSkip = _shortcutsOfStep != null && !everyLine;
            var value = 0f;
            for (var i = 0; i < _steps.Length; i++)
            {
                if (canSkip)
                {
                    var end = _shortcutsOfStep[i + 1];
                    for (var s = _shortcutsOfStep[i]; s < end; s++)
                    {
                        ref readonly var shortcut = ref _shortcuts[s];
                        if (!Decides(shortcut.operation, Operand(shortcut.step, inputValues, lineResults))) continue;
                        i = shortcut.step; // It is calculated below as usual, the value before it does not matter
                        break;
                    }
                }

                ref readonly var step = ref _steps[i];
                switch (step.operation)
                {
                    case HVRVixxyAggregatorOperation.Start: value = Operand(i, inputValues, lineResults); break;
                    case HVRVixxyAggregatorOperation.Add: value += Operand(i, inputValues, lineResults); break;
                    case HVRVixxyAggregatorOperation.Subtract: value -= Operand(i, inputValues, lineResults); break;
                    case HVRVixxyAggregatorOperation.Multiply: value = Multiply(value, Operand(i, inputValues, lineResults)); break;
                    case HVRVixxyAggregatorOperation.Divide: value = Divide(value, Operand(i, inputValues, lineResults), step.whenUndefined); break;
                    case HVRVixxyAggregatorOperation.Repeat: value = Repeat(value, Operand(i, inputValues, lineResults)); break;
                    case HVRVixxyAggregatorOperation.Absolute: value = Mathf.Abs(value); break;
                    case HVRVixxyAggregatorOperation.Ceil: value = Mathf.Ceil(value); break;
                    case HVRVixxyAggregatorOperation.Floor: value = Mathf.Floor(value); break;
                    case HVRVixxyAggregatorOperation.Round: value = Round(value); break;
                    case HVRVixxyAggregatorOperation.Cos: value = NumberOr(Mathf.Cos(value), 0f); break;
                    case HVRVixxyAggregatorOperation.Sin: value = NumberOr(Mathf.Sin(value), 0f); break;
                    case HVRVixxyAggregatorOperation.Tan: value = Tan(value, step.whenUndefined); break;
                    case HVRVixxyAggregatorOperation.Acos: value = NumberOr(Mathf.Acos(NearOne(value)), step.whenUndefined); break;
                    case HVRVixxyAggregatorOperation.Asin: value = NumberOr(Mathf.Asin(NearOne(value)), step.whenUndefined); break;
                    case HVRVixxyAggregatorOperation.Atan: value = NumberOr(Mathf.Atan(value), 0f); break;
                    case HVRVixxyAggregatorOperation.Remap: value = Remap(value, step.fromMin, step.fromMax, step.toMin, step.toMax, step.clamp); break;
                    case HVRVixxyAggregatorOperation.GreaterThan:
                    case HVRVixxyAggregatorOperation.LessThan:
                    case HVRVixxyAggregatorOperation.GreaterOrEqual:
                    case HVRVixxyAggregatorOperation.LessOrEqual:
                    case HVRVixxyAggregatorOperation.And:
                    case HVRVixxyAggregatorOperation.Or:
                    case HVRVixxyAggregatorOperation.Xor:
                        value = Boolean(step.operation, value, Operand(i, inputValues, lineResults));
                        break;
                    case HVRVixxyAggregatorOperation.Not: value = Boolean(step.operation, value, 0f); break;
                    // A curve without points does nothing
                    case HVRVixxyAggregatorOperation.Curve: if (step.curve != null) value = step.curve.Evaluate(value); break;
                }
                lineResults[i] = value;
            }
            return value;
        }

        private float Operand(int index, float[] inputValues, float[] lineResults)
        {
            ref readonly var step = ref _steps[index];
            switch (step.operand)
            {
                case HVRVixxyAggregatorOperandKind.Number: return step.number;
                case HVRVixxyAggregatorOperandKind.Line: return step.line >= 0 && step.line < index ? lineResults[step.line] : 0f;
                default: return _inputOfStep[index] >= 0 ? inputValues[_inputOfStep[index]] : 0f; // No address is the same as 0
            }
        }

        /// Always 0 if one of them is, even if the other one is too large to be a number.
        private static float Multiply(float a, float b) => a == 0f || b == 0f ? 0f : a * b;

        internal static bool IsTrue(float value) => value != 0f && !float.IsNaN(value);

        internal static float Boolean(HVRVixxyAggregatorOperation operation, float a, float b)
        {
            var result = operation switch
            {
                HVRVixxyAggregatorOperation.GreaterThan => a > b,
                HVRVixxyAggregatorOperation.LessThan => a < b,
                HVRVixxyAggregatorOperation.GreaterOrEqual => a >= b,
                HVRVixxyAggregatorOperation.LessOrEqual => a <= b,
                HVRVixxyAggregatorOperation.And => IsTrue(a) && IsTrue(b),
                HVRVixxyAggregatorOperation.Or => IsTrue(a) || IsTrue(b),
                HVRVixxyAggregatorOperation.Xor => IsTrue(a) != IsTrue(b),
                HVRVixxyAggregatorOperation.Not => !IsTrue(a),
                _ => false
            };
            return result ? 1f : 0f;
        }

        internal static float Round(float value) => (float)Math.Round(value, MidpointRounding.AwayFromZero);

        /// Always gives a number: a divisor so small that the result is too large to be one counts as zero.
        internal static float Divide(float value, float divisor, float whenUndefined)
        {
            if (divisor == 0f) return whenUndefined;
            return NumberOr(value / divisor, whenUndefined);
        }

        private static float NumberOr(float result, float whenUndefined) => float.IsNaN(result) || float.IsInfinity(result) ? whenUndefined : result;

        /// The sign of the length does not matter. There is nothing between 0 and a length of 0: the result is 0.
        internal static float Repeat(float value, float length) => NumberOr(Mathf.Repeat(value, Mathf.Abs(length)), 0f);

        /// How close to a quarter turn Tan has no result. A float is never exactly a quarter turn, and would give millions.
        internal const float TanTolerance = 0.0001f;

        internal static float Tan(float value, float whenUndefined) => Mathf.Abs(Mathf.Cos(value)) < TanTolerance ? whenUndefined : NumberOr(Mathf.Tan(value), whenUndefined);

        /// Calculations are not exact: a value barely outside -1 to 1 was meant to be -1 or 1, which have an Acos and an Asin.
        internal static float NearOne(float value)
        {
            const float tolerance = 0.00001f;
            if (value > 1f && value <= 1f + tolerance) return 1f;
            if (value < -1f && value >= -1f - tolerance) return -1f;
            return value;
        }

        /// An empty "from" range gives the start of the "to" range, as the position in it cannot be known.
        internal static float Remap(float value, float fromMin, float fromMax, float toMin, float toMax, bool clamp)
        {
            if (Mathf.Approximately(fromMin, fromMax)) return toMin;

            var position = (value - fromMin) / (fromMax - fromMin);
            if (clamp)
            {
                if (position <= 0f) return toMin;
                if (position >= 1f) return toMax;
            }
            return toMin + (toMax - toMin) * position;
        }
    }

    internal static class HVRVixxyAggregatorOrder
    {
        /// Finds an order in which every aggregator comes after the ones which compute its inputs. When several have the same output, the
        /// first one is kept. The ones in a loop, or which depend on a loop, have no place in that order: they are refused.
        public static void Sort(IReadOnlyList<HVRVixxyAggregatorCalculation> aggregators, List<HVRVixxyAggregatorCalculation> inOrder, List<HVRVixxyAggregatorCalculation> refusedForLoop, List<HVRVixxyAggregatorCalculation> refusedForSameOutput)
        {
            inOrder.Clear();
            refusedForLoop.Clear();
            refusedForSameOutput.Clear();

            var outputs = new HashSet<int>();
            var kept = new List<HVRVixxyAggregatorCalculation>();
            foreach (var aggregator in aggregators)
            {
                if (outputs.Add(aggregator.OutputId)) kept.Add(aggregator);
                else refusedForSameOutput.Add(aggregator);
            }

            // For each address, the aggregators which wait for it. No recursion: avatars may contain any number of them.
            var waitingFor = new Dictionary<int, List<int>>();
            var remainingInputs = new int[kept.Count];
            for (var i = 0; i < kept.Count; i++)
            {
                foreach (var inputId in kept[i].InputIds)
                {
                    if (!outputs.Contains(inputId)) continue;
                    if (!waitingFor.TryGetValue(inputId, out var list)) waitingFor.Add(inputId, list = new List<int>());
                    list.Add(i);
                    remainingInputs[i]++;
                }
                if (remainingInputs[i] == 0) inOrder.Add(kept[i]);
            }

            for (var next = 0; next < inOrder.Count; next++)
            {
                if (!waitingFor.TryGetValue(inOrder[next].OutputId, out var list)) continue;
                foreach (var i in list)
                {
                    remainingInputs[i]--;
                    if (remainingInputs[i] == 0) inOrder.Add(kept[i]);
                }
            }

            for (var i = 0; i < kept.Count; i++)
            {
                if (remainingInputs[i] > 0) refusedForLoop.Add(kept[i]);
            }
        }
    }
}
