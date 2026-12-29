using System.Collections.Generic;
using System.Linq;
using HVR.Basis.Comms;
using UnityEngine;

namespace HVR.Vixxy.Editor
{
    /// Something the user should know about an aggregator.
    internal class VAggregatorIssue
    {
        /// The line that this is about, or OutputLine.
        internal int line;
        internal string text;

        internal const int OutputLine = -1;
    }

    internal static class VAggregatorChecks
    {
        internal const string EmptyAddress = "Choose an address. An empty one counts as 0.";
        internal const string EmptyOutput = "Choose an output address, otherwise this value does nothing.";
        internal const string FirstIsNotStart = "The first line should be Start: before it, the value is 0.";
        internal const string NoSteps = "Add a step, otherwise the result is always 0.";
        internal const string NeedsEarlierLine = "Choose an earlier line. This one counts as 0.";
        internal const string EmptyFromRange = "The \"from\" range is empty: the result is always the first number of the \"to\" range.";
        internal const string EmptyCurve = "The curve has no points, so this step does nothing.";
        internal const string DivisionByZero = "This always divides by zero.";
        internal const string Loop = "This input depends on this value. Values in a loop are ignored.";
        internal const string AlreadyGiven = "Something else already gives a value to this address. Choose another one for the output.";

        internal static List<VAggregatorIssue> Of(HVRVixxyAggregatorVariable my, VAggregatorAddresses addresses)
        {
            var issues = new List<VAggregatorIssue>();
            void Add(int line, string text) => issues.Add(new VAggregatorIssue { line = line, text = text });

            var hasOutput = my.output.TryResolvePath(out var output);
            for (var i = 0; i < my.steps.Length; i++)
            {
                var step = my.steps[i];
                if (i == 0 && step.operation != HVRVixxyAggregatorOperation.Start) Add(i, FirstIsNotStart);
                if (step.operation == HVRVixxyAggregatorOperation.Remap && Mathf.Approximately(step.fromMin, step.fromMax)) Add(i, EmptyFromRange);
                if (step.operation == HVRVixxyAggregatorOperation.Curve && !step.HasCurve) Add(i, EmptyCurve);
                if (!step.HasOperand) continue;

                if (step.IsAlwaysDividingByZero()) Add(i, DivisionByZero);
                if (step.operand == HVRVixxyAggregatorOperandKind.Line && (step.line < 0 || step.line >= i)) Add(i, NeedsEarlierLine);
                if (step.operand != HVRVixxyAggregatorOperandKind.Variable) continue;

                if (!step.address.TryResolvePath(out var input)) Add(i, EmptyAddress);
                else if (hasOutput && DependsOn(input, output, my, addresses)) Add(i, Loop);
            }
            if (my.steps.Length == 0) Add(VAggregatorIssue.OutputLine, NoSteps);

            if (!hasOutput)
            {
                Add(VAggregatorIssue.OutputLine, EmptyOutput);
                return issues;
            }

            foreach (var other in addresses.Aggregators)
            {
                if (other != my && other.output.TryResolvePath(out var otherOutput) && otherOutput == output)
                {
                    Add(VAggregatorIssue.OutputLine, $"Another value of \"{addresses.ComponentOf(other).name}\" has the same output. Only the first one in the hierarchy is used.");
                }
            }
            if (HVRAddress.IsSystemAddressName(output) || output.StartsWith(VAggregatorAddresses.FaceTrackingPrefix, System.StringComparison.Ordinal) || addresses.Find(output) is { source: VAddressSource.Measure })
            {
                Add(VAggregatorIssue.OutputLine, AlreadyGiven);
            }
            foreach (var menu in addresses.MenuItems)
            {
                if (menu.TryResolveActualControl(out var control) && control.address.TryResolvePath(out var address) && address == output)
                {
                    Add(VAggregatorIssue.OutputLine, $"The menu item \"{menu.name}\" changes the same address. It will have no effect, as the result is put back.");
                }
            }
            return issues;
        }

        /// True if the value of input is calculated, directly or not, from the output of my.
        private static bool DependsOn(string input, string output, HVRVixxyAggregatorVariable my, VAggregatorAddresses addresses)
        {
            var visited = new HashSet<string>();
            var toVisit = new Stack<string>();
            toVisit.Push(input);
            while (toVisit.Count > 0)
            {
                var current = toVisit.Pop();
                if (current == output) return true;
                if (!visited.Add(current)) continue;
                foreach (var aggregator in addresses.Aggregators)
                {
                    if (aggregator == my || !aggregator.output.TryResolvePath(out var path) || path != current) continue;
                    foreach (var next in HVRVixxyAggregatorBake.Of(aggregator.steps).inputs) toVisit.Push(next);
                }
            }
            return false;
        }

        /// True if nothing in the avatar gives a value to that input. External software may still do so, using OSC.
        internal static bool IsProvidedByNothing(string input, VAggregatorAddresses addresses)
        {
            if (HVRAddress.IsSystemAddressName(input) || input.StartsWith(VAggregatorAddresses.FaceTrackingPrefix, System.StringComparison.Ordinal)) return false;
            var known = addresses.Find(input);
            return known == null || known.source == VAddressSource.Control && !known.hasMenu;
        }

        /// The controls and the other values which make that input synced, even when my does not.
        internal static List<string> OthersSyncing(HVRVixxyAggregatorVariable my, string input, VAggregatorAddresses addresses)
        {
            var names = new List<string>();
            foreach (var control in addresses.Controls)
            {
                if (control.networked && control.address.TryResolvePath(out var path) && path == input) names.Add(control.name);
            }
            foreach (var other in addresses.Aggregators)
            {
                if (other == my || !other.output.TryResolvePath(out var output) || !HVRVixxyAggregatorBake.Of(other.steps).inputs.Contains(input)) continue;
                if (!HVRVixxyAggregatorInputRange.Find(other.inputRanges, input).notSynced) names.Add($"{addresses.ComponentOf(other).name}: {output}");
            }
            return names;
        }

        /// The controls and the other values which use the output of my.
        internal static List<(string name, Component component, HVRVixxyAggregatorVariable variableNullable)> UsersOf(HVRVixxyAggregatorVariable my, VAggregatorAddresses addresses)
        {
            var users = new List<(string, Component, HVRVixxyAggregatorVariable)>();
            if (!my.output.TryResolvePath(out var address)) return users;
            foreach (var control in addresses.Controls)
            {
                if (control.address.TryResolvePath(out var path) && path == address) users.Add((control.name, control, null));
            }
            foreach (var other in addresses.Aggregators)
            {
                if (other == my || !HVRVixxyAggregatorBake.Of(other.steps).inputs.Contains(address)) continue;
                var component = addresses.ComponentOf(other);
                users.Add((other.output.TryResolvePath(out var result) ? $"{component.name}: {result}" : component.name, component, other));
            }
            return users;
        }

        /// The aggregator which calculates the value of that control, or null.
        internal static HVRVixxyAggregator ComputedBy(HVRVixxyControl control)
        {
            if (!control.address.TryResolvePath(out var address)) return null;
            var avatar = HVRCommsUtil.GetAvatar(control);
            var root = avatar != null ? avatar.transform : control.transform.root;
            foreach (var aggregator in root.GetComponentsInChildren<HVRVixxyAggregator>(true))
            {
                foreach (var variable in aggregator.variables)
                {
                    if (variable.output.TryResolvePath(out var output) && output == address) return aggregator;
                }
            }
            return null;
        }
    }

    /// Changes to the list of steps. The lines which other steps refer to keep being the same steps.
    internal static class VAggregatorSteps
    {
        internal static HVRVixxyAggregatorStep[] Move(HVRVixxyAggregatorStep[] steps, int from, int to)
        {
            var order = Enumerable.Range(0, steps.Length).ToList();
            order.RemoveAt(from);
            order.Insert(to, from);
            return Reorder(steps, order);
        }

        internal static HVRVixxyAggregatorStep[] Remove(HVRVixxyAggregatorStep[] steps, int index)
        {
            return Reorder(steps, Enumerable.Range(0, steps.Length).Where(i => i != index).ToList());
        }

        internal static HVRVixxyAggregatorStep[] Add(HVRVixxyAggregatorStep[] steps, HVRVixxyAggregatorOperation operation)
        {
            return steps.Append(HVRVixxyAggregatorStep.New(operation)).ToArray();
        }

        private static HVRVixxyAggregatorStep[] Reorder(HVRVixxyAggregatorStep[] steps, List<int> order)
        {
            return order.Select(old =>
            {
                var step = steps[old];
                step.line = step.operand == HVRVixxyAggregatorOperandKind.Line ? order.IndexOf(step.line) : 0; // -1 if that line was removed
                return step;
            }).ToArray();
        }

        internal static bool IsAlwaysDividingByZero(this HVRVixxyAggregatorStep step)
        {
            return step.operation == HVRVixxyAggregatorOperation.Divide && step.operand == HVRVixxyAggregatorOperandKind.Number && step.number == 0f;
        }

        /// Gives the curves of the previous steps to the new ones, in the same order.
        internal static void KeepCurves(HVRVixxyAggregatorStep[] previous, HVRVixxyAggregatorStep[] steps)
        {
            var curves = new Queue<AnimationCurve>(previous.Where(step => step.operation == HVRVixxyAggregatorOperation.Curve && step.HasCurve).Select(step => step.curve));
            for (var i = 0; i < steps.Length && curves.Count > 0; i++)
            {
                if (steps[i].operation == HVRVixxyAggregatorOperation.Curve) steps[i].curve = curves.Dequeue();
            }
        }

        /// True if both have the same steps, other than the shape of their curves: a formula does not tell it. What a step does not use
        /// is not compared.
        internal static bool AreSame(HVRVixxyAggregatorStep[] a, HVRVixxyAggregatorStep[] b)
        {
            if (a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
            {
                HVRVixxyAggregatorStep x = a[i], y = b[i];
                if (x.operation != y.operation) return false;
                if (x.operation == HVRVixxyAggregatorOperation.Remap)
                {
                    if (x.fromMin != y.fromMin || x.fromMax != y.fromMax || x.toMin != y.toMin || x.toMax != y.toMax || x.clamp != y.clamp) return false;
                }
                if (x.CanBeUndefined && x.whenUndefined != y.whenUndefined) return false;
                if (!x.HasOperand) continue;
                if (x.operand != y.operand) return false;
                x.address.TryResolvePath(out var pathX);
                y.address.TryResolvePath(out var pathY);
                switch (x.operand)
                {
                    case HVRVixxyAggregatorOperandKind.Variable when pathX != pathY:
                    case HVRVixxyAggregatorOperandKind.Number when x.number != y.number:
                    case HVRVixxyAggregatorOperandKind.Line when x.line != y.line:
                        return false;
                }
            }
            return true;
        }
    }
}
