using System;
using System.Collections.Generic;
using System.Linq;
using HVR.Basis.Comms;
using HVR.Basis.Comms.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using static HVR.Vixxy.Editor.HVRVixxyAggregatorEditor;

namespace HVR.Vixxy.Editor
{
    /// One value in the inspector. Reads from top to bottom like a small calculation: the formula, the steps, a test, and the output.
    internal class VAggregatorVariableEditor
    {
        private const float HandleWidth = 16f, LineWidth = 20f, OperationWidth = 102f, LongOperationWidth = 156f, OperandWidth = 74f, ResultWidth = 46f, NumberWidth = 42f;

        /// In the order of Operations
        internal static readonly List<string> OperationLabels = new() { "Start", "+ Add", "\u2212 Subtract", "\u00D7 Multiply", "\u00F7 Divide", "|x| Absolute", "Ceil", "Floor", "Round", "Repeat (floor mod)", "Remap", "Curve", "Cos", "Sin", "Tan", "Acos", "Asin", "Atan",
            "> Greater than", "< Less than", ">= Greater or equal to", "<= Less or equal to", "And", "Or", "Not", "Xor" };
        internal static readonly List<HVRVixxyAggregatorOperation> Operations = new()
        {
            HVRVixxyAggregatorOperation.Start, HVRVixxyAggregatorOperation.Add, HVRVixxyAggregatorOperation.Subtract, HVRVixxyAggregatorOperation.Multiply,
            HVRVixxyAggregatorOperation.Divide, HVRVixxyAggregatorOperation.Absolute, HVRVixxyAggregatorOperation.Ceil, HVRVixxyAggregatorOperation.Floor, HVRVixxyAggregatorOperation.Round,
            HVRVixxyAggregatorOperation.Repeat, HVRVixxyAggregatorOperation.Remap, HVRVixxyAggregatorOperation.Curve,
            HVRVixxyAggregatorOperation.Cos, HVRVixxyAggregatorOperation.Sin, HVRVixxyAggregatorOperation.Tan,
            HVRVixxyAggregatorOperation.Acos, HVRVixxyAggregatorOperation.Asin, HVRVixxyAggregatorOperation.Atan,
            HVRVixxyAggregatorOperation.GreaterThan, HVRVixxyAggregatorOperation.LessThan, HVRVixxyAggregatorOperation.GreaterOrEqual, HVRVixxyAggregatorOperation.LessOrEqual,
            HVRVixxyAggregatorOperation.And, HVRVixxyAggregatorOperation.Or, HVRVixxyAggregatorOperation.Not, HVRVixxyAggregatorOperation.Xor
        };
        internal const string MathCategory = "Math operators";
        internal const string BooleanCategory = "Boolean algebra";
        internal static string CategoryOf(HVRVixxyAggregatorOperation operation) => new HVRVixxyAggregatorStep { operation = operation }.IsBoolean ? BooleanCategory : MathCategory;
        /// The same text in the menu of a dropdown, where the symbol / makes a submenu.
        internal static string MenuPathOf(string operationLabel) => $"{CategoryOf(Operations[OperationLabels.IndexOf(operationLabel)])}/{operationLabel}";
        private static readonly List<string> OperandLabels = new() { "Address", "Number", "Line" };

        /// How far the sliders go when an input has no limit, such as the result of a division.
        private const float MaximumTest = 10000f;
        /// Values given to the inputs in Edit Mode to try the calculation. They are never saved.
        internal readonly Dictionary<string, float> TestValues = new();

        internal VAggregatorAddresses Addresses { get; private set; }

        /// Which value of the component this is about.
        internal int Index;
        internal readonly VisualElement Root = new() { name = Section };
        private readonly HVRVixxyAggregatorEditor _inspector;
        private HVRVixxyAggregator Component => (HVRVixxyAggregator)_inspector.target;
        internal SerializedObject serializedObject => _inspector.serializedObject;
        /// Not kept in a field: Unity may replace it, for example after an Undo.
        private HVRVixxyAggregatorVariable My => Component.variables[Index];
        private Label _title;
        private VisualElement _content;
        private VisualElement _formulaStatus;
        private Button _generate;
        private TextField _formulaField;
        private HVRVixxyAggregatorStep[] _seenSteps;
        private string _seenFormula;
        private string _shape;
        private VisualElement _inputsContent;
        private string _shapeOfInputs;
        private readonly List<VisualElement> _stepIssues = new();
        private VisualElement _outputNotes;
        private readonly List<VisualElement> _rows = new();
        private readonly List<Label> _resultLabels = new();
        private readonly List<(string address, Label label, Slider slider)> _inputs = new();
        private readonly List<(string address, Label label)> _shownRanges = new();
        private readonly List<(string address, Label note)> _syncedNotes = new();
        private Label _range;
        private Label _testResult;
        private HVRVixxyAggregatorBake _bake;

        internal VAggregatorVariableEditor(HVRVixxyAggregatorEditor inspector, int index)
        {
            _inspector = inspector;
            Index = index;
        }

        private string Path(string field) => $"{nameof(HVRVixxyAggregator.variables)}.Array.data[{Index}].{field}";

        /// Builds this value again.
        internal void Rebuild(VAggregatorAddresses all)
        {
            Root.Clear();
            _title = VUI.Bold("");
            _title.name = Title;
            Root.Add(_title);
            _content = new VisualElement();
            Root.Add(_content);
            BuildContent(all);
        }

        /// The fields change the values by themselves. This is only built again when it would show something else: building it takes the
        /// focus away from the field that is being edited.
        internal void WhenChanged(VAggregatorAddresses all)
        {
            if (_shape != ShapeOf(My))
            {
                Rebuild(all);
                return;
            }
            _bake = HVRVixxyAggregatorBake.Of(My.steps);
            Addresses = all.For(My);
            var areInputsChanged = _shapeOfInputs != ShapeOfInputs();
            if (areInputsChanged && AddMissingRanges()) Save();
            RefreshNotes();
            WriteFormulaWhenStepsChanged();
            if (areInputsChanged) FillInputs();
            RefreshFormula(My.formula);
            RefreshHeader();
            RefreshTestRanges();
            RefreshValues();
        }

        /// Removes the fields: they would still write to the place that this value had, even after it was moved.
        internal void Clear()
        {
            Root.Unbind();
            Root.Clear();
            _seenSteps = null; // The steps may change while this is not shown
        }

        internal static string OutputOf(HVRVixxyAggregatorVariable variable) => variable.output.TryResolvePath(out var output) ? output : "no output";

        private void RefreshHeader()
        {
            SetText(_title, $"Value #{Index + 1} ({OutputOf(My)})");
        }

        /// What decides which fields there are. This must not have anything that changes while typing in a field.
        private static string ShapeOf(HVRVixxyAggregatorVariable my)
        {
            var steps = my.steps.Select(step => $"{step.operation}/{step.operand}/{step.line}");
            return $"{my.formulaFrozen}\n{string.Join("\n", steps)}";
        }

        /// The warnings, and who uses the output. These are shown next to the fields, so the fields can stay.
        private void RefreshNotes()
        {
            var issues = VAggregatorChecks.Of(My, Addresses);
            for (var i = 0; i < _stepIssues.Count; i++)
            {
                _stepIssues[i].Clear();
                AddIssues(_stepIssues[i], issues, i);
            }
            _outputNotes.Clear();
            AddIssues(_outputNotes, issues, VAggregatorIssue.OutputLine);
            AddUsers(_outputNotes);
        }

        /// Changes the component as one Undo step, then builds the inspector again.
        private void Change(string undoName, Action change, bool keepFields = false)
        {
            _inspector.Change(undoName, () =>
            {
                change();
                Addresses = VAggregatorAddresses.Of(Component).For(My);
                AddMissingRanges();
                AddMissingCurves();
                WriteFormulaWhenStepsChanged(); // Before the end of this, so that it is part of the same Undo step
            }, keepFields);
        }

        /// Networked inputs which do not go from 0 to 1 need to have their range written in the component, because the runtime does not
        /// know the usual ranges. The ranges which are already there are kept. Returns true if any was added.
        private bool AddMissingRanges()
        {
            var isAnyAdded = false;
            foreach (var input in HVRVixxyAggregatorBake.Of(My.steps).inputs)
            {
                if (!Addresses.IsNetworked(input) || My.inputRanges.Any(existing => existing.address == input)) continue;
                var usual = Addresses.UsualRangeOf(input);
                if (usual.min == 0f && usual.max == 1f) continue;
                My.inputRanges = My.inputRanges.Append(usual).ToArray();
                isAnyAdded = true;
            }
            return isAnyAdded;
        }

        /// A new curve is a line which does not change the value, over the range that the value has at this step.
        private void AddMissingCurves()
        {
            for (var i = 0; i < My.steps.Length; i++)
            {
                if (My.steps[i].operation != HVRVixxyAggregatorOperation.Curve || My.steps[i].HasCurve) continue;
                var range = Addresses.RangesOfLines(My)[i];
                My.steps[i].curve = range.x < range.y && VAggregatorAddresses.IsFinite(range) ? AnimationCurve.Linear(range.x, range.x, range.y, range.y) : AnimationCurve.Linear(0f, 0f, 1f, 1f);
            }
        }

        private void BuildContent(VAggregatorAddresses all)
        {
            _shape = ShapeOf(My);
            Addresses = all.For(My);
            _bake = HVRVixxyAggregatorBake.Of(My.steps);
            WriteFormulaWhenStepsChanged();
            _rows.Clear();
            _resultLabels.Clear();
            _stepIssues.Clear();

            if (Calculation is { IsRefused: true }) _content.Add(VUI.Help("This value is ignored: it is in a loop, or another one has the same output.", HelpBoxMessageType.Error));

            _content.Add(BuildFormula());
            _content.Add(BuildSteps());
            _inputsContent = new VisualElement();
            _content.Add(_inputsContent);
            FillInputs();
            _content.Add(BuildOutput());
            RefreshNotes();

            _content.Bind(serializedObject);
            RefreshHeader();
            RefreshValues();
        }

        /// The inputs change while an address is being typed in a step. They are apart from the steps, so that its field stays.
        private void FillInputs()
        {
            _shapeOfInputs = ShapeOfInputs();
            _inputsContent.Clear();
            _inputs.Clear();
            _shownRanges.Clear();
            _syncedNotes.Clear();
            _testResult = null;

            var unrecognized = _bake.inputs.Where(input => VAggregatorChecks.IsProvidedByNothing(input, Addresses)).ToList();
            if (unrecognized.Count > 0) _inputsContent.Add(BuildUnrecognized(unrecognized));
            if (_bake.inputs.Length > 0) _inputsContent.Add(BuildInputs());
        }

        private string ShapeOfInputs()
        {
            return string.Join("\n", _bake.inputs.Select(input => $"{Addresses.IsNetworked(input)}/{VAggregatorChecks.IsProvidedByNothing(input, Addresses)}/{input}"));
        }

        // ---------- formula ----------

        private VisualElement BuildFormula()
        {
            var box = VUI.Box();
            var row = VUI.Row();
            row.Add(VUI.Bold("Formula", 60));
            var field = new TextField { name = FormulaField, bindingPath = Path(nameof(HVRVixxyAggregatorVariable.formula)), value = My.formula };
            _formulaField = field;
            field.style.flexGrow = 1;
            field.style.flexShrink = 1;
            field.SetEnabled(!My.formulaFrozen);
            field.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue != My.formula)
                {
                    serializedObject.Update();
                    serializedObject.FindProperty(Path(nameof(HVRVixxyAggregatorVariable.formula))).stringValue = evt.newValue;
                    serializedObject.ApplyModifiedProperties();
                }
                _seenFormula = evt.newValue;
                RefreshFormula(evt.newValue);
            });
            row.Add(field);

            _generate = VUI.Btn("Generate steps", () => Generate(field.value));
            _generate.name = GenerateButton;
            var edit = VUI.Btn("Edit", () => Change("Edit formula", () => My.formulaFrozen = false), tooltip: "The steps stay as they are until you generate them again.");
            edit.name = EditButton;
            row.Add(My.formulaFrozen ? edit : _generate);
            box.Add(row);

            _formulaStatus = new VisualElement { name = FormulaStatus };
            box.Add(_formulaStatus);
            RefreshFormula(My.formula);
            return box;
        }

        /// Keeps the formula equal to the steps when these are changed. What was typed is kept if it already gives the same steps, and a
        /// formula which has not been turned into steps yet stays until a step is changed.
        private void WriteFormulaWhenStepsChanged()
        {
            var isFirstTime = _seenSteps == null;
            var areStepsChanged = isFirstTime || !VAggregatorSteps.AreSame(_seenSteps, My.steps);
            // Both change at once when an Undo brings back the formula from before, which must not be replaced.
            var isFormulaChanged = _seenFormula != My.formula;
            _seenSteps = (HVRVixxyAggregatorStep[])My.steps.Clone();
            _seenFormula = My.formula;
            if (isFirstTime || !areStepsChanged || isFormulaChanged) return;

            if (IsFormulaOfSteps()) return;
            var text = My.steps.Length == 0 ? "" : VAggregatorFormula.FromSteps(My.steps, Addresses.NameOf);
            if (text == null) return; // Too long: the inspector says that it does not match

            // Not an Undo step by itself: after undoing the change of the step, it is written again.
            My.formula = _seenFormula = text;
            Save();
            _formulaField?.SetValueWithoutNotify(text);
        }

        private void Save()
        {
            EditorUtility.SetDirty(Component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(Component);
            serializedObject.Update();
        }

        private bool IsFormulaOfSteps()
        {
            var formula = VAggregatorFormula.Parse(My.formula);
            if (formula.Error != null) return false;
            var names = formula.Names.Select(name => Addresses.Resolve(name)).ToList();
            if (names.Any(name => name.IsAmbiguous)) return false;
            // The same calculation can be done by different steps
            return VAggregatorSteps.AreSame(My.steps, GenerateFrom(formula, names)) || My.formula == VAggregatorFormula.FromSteps(My.steps, Addresses.NameOf);
        }

        private void RefreshFormula(string text)
        {
            _formulaStatus.Clear();
            var isEmpty = string.IsNullOrWhiteSpace(text);
            var formula = VAggregatorFormula.Parse(text);
            var names = formula.Names.Select(name => Addresses.Resolve(name)).ToList();
            var isValid = formula.Error == null && !names.Any(name => name.IsAmbiguous);
            _generate.SetEnabled(isValid);
            if (isEmpty)
            {
                if (My.formulaFrozen && My.steps.Length > 0) _formulaStatus.Add(Note(NoLongerMatches));
                return;
            }

            if (My.formulaFrozen)
            {
                if (!IsFormulaOfSteps()) _formulaStatus.Add(Note(NoLongerMatches));
                else _formulaStatus.Add(new Label("This is what the steps below calculate."));
                return;
            }

            if (formula.Error != null)
            {
                var before = text.Substring(0, formula.ErrorPosition);
                if (before.Length > 20) before = "\u2026" + before.Substring(before.Length - 20);
                _formulaStatus.Add(VUI.Help($"{formula.Error}\n{before}\u25B6{text.Substring(formula.ErrorPosition)}", HelpBoxMessageType.Error));
                return;
            }

            foreach (var name in names) AddNameStatus(text, name);
        }

        /// Shows what a name became, or lets the user choose.
        private void AddNameStatus(string text, VResolvedName name)
        {
            if (name.IsAmbiguous)
            {
                _formulaStatus.Add(VUI.Help($"Several addresses are named {name.name.text}. Which one is it?", HelpBoxMessageType.Warning));
            }
            else if (!name.isKnown)
            {
                _formulaStatus.Add(Note($"{name.name.text}: nothing in this avatar has this address. It will be used as typed.{(name.name.text.Contains('/') ? " To divide, put spaces around /." : "")}{(name.suggestions.Count > 0 ? " Did you mean:" : "")}"));
            }
            else if (name.address != name.name.text)
            {
                _formulaStatus.Add(new Label($"{name.name.text} {HVR_EditorHelpers.ArrowRightSymbol} {name.address}"));
            }
            if (name.suggestions.Count == 0) return;

            var row = VUI.Row();
            row.style.flexWrap = Wrap.Wrap;
            foreach (var suggestion in name.suggestions)
            {
                row.Add(VUI.Btn(suggestion, () => Change("Choose address", () => My.formula = VAggregatorFormula.ReplaceName(text, name.name, suggestion))));
            }
            _formulaStatus.Add(row);
        }

        private static HVRVixxyAggregatorStep[] GenerateFrom(VAggregatorFormula formula, List<VResolvedName> names)
        {
            return formula.Generate(name => names.First(resolved => resolved.name.Equals(name)).address);
        }

        /// Writes the steps and freezes the formula. Does nothing if the formula cannot be used.
        internal bool Generate(string text)
        {
            var formula = VAggregatorFormula.Parse(text);
            var names = formula.Names.Select(name => Addresses.Resolve(name)).ToList();
            if (formula.Error != null || names.Any(name => name.IsAmbiguous)) return false;

            Change("Generate steps", () =>
            {
                My.formula = text;
                var previous = My.steps;
                My.steps = GenerateFrom(formula, names);
                VAggregatorSteps.KeepCurves(previous, My.steps);
                My.formulaFrozen = true;
                var inputs = HVRVixxyAggregatorBake.Of(My.steps).inputs;
                My.inputRanges = My.inputRanges.Where(range => inputs.Contains(range.address)).ToArray();
            });
            return true;
        }

        private static Label Note(string text)
        {
            var label = new Label(text);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.unityFontStyleAndWeight = FontStyle.Italic;
            return label;
        }

        private static void AddIssues(VisualElement parent, List<VAggregatorIssue> issues, int line)
        {
            foreach (var issue in issues)
            {
                if (issue.line != line) continue;
                var help = VUI.Help(issue.text, HelpBoxMessageType.Warning);
                help.name = Issue;
                parent.Add(help);
            }
        }

        // ---------- steps ----------

        private VisualElement BuildSteps()
        {
            var box = VUI.Box();
            box.Add(VUI.Bold("Steps"));
            var stepsSp = serializedObject.FindProperty(Path(nameof(HVRVixxyAggregatorVariable.steps)));
            for (var i = 0; i < My.steps.Length; i++)
            {
                var row = BuildStep(i, stepsSp.GetArrayElementAtIndex(i));
                var rowIssues = new VisualElement();
                _stepIssues.Add(rowIssues);
                row.Add(rowIssues);
                _rows.Add(row);
                box.Add(row);
            }

            Button add = null;
            add = VUI.Btn("+ Add step", () => VOperationSelection.Show(add.worldBound, AddStep));
            add.name = AddStepButton;
            box.Add(add);
            return box;
        }

        internal void AddStep(HVRVixxyAggregatorOperation operation) => Change("Add step", () => My.steps = VAggregatorSteps.Add(My.steps, operation));

        private VisualElement BuildStep(int index, SerializedProperty stepSp)
        {
            var step = My.steps[index];
            var container = new VisualElement { name = StepRow + index };
            container.style.marginTop = 2;
            var row = VUI.Row();
            container.Add(row);

            row.Add(Handle(index));
            row.Add(VUI.Fixed((index + 1).ToString(), LineWidth));

            var operation = Dropdown(OperationLabels, Operations.IndexOf(step.operation), OperationWidth, picked => ChangeStep(index, "Change operation", (ref HVRVixxyAggregatorStep s) =>
            {
                s.operation = Operations[picked];
            }), MenuPathOf);
            if (step.operation is HVRVixxyAggregatorOperation.Cos or HVRVixxyAggregatorOperation.Sin or HVRVixxyAggregatorOperation.Tan
                or HVRVixxyAggregatorOperation.Acos or HVRVixxyAggregatorOperation.Asin or HVRVixxyAggregatorOperation.Atan)
            {
                operation.tooltip = "The angle is in radians: a full turn is 6.2832";
            }
            else if (step.operation == HVRVixxyAggregatorOperation.Repeat)
            {
                operation.style.width = operation.style.minWidth = LongOperationWidth;
                operation.tooltip = "Goes from 0 to this value, then starts again from 0. Repeating by 1 turns 1.25 into 0.25, and -0.25 into 0.75";
            }
            else if (step.IsBoolean)
            {
                var isComparison = step.operation is HVRVixxyAggregatorOperation.GreaterThan or HVRVixxyAggregatorOperation.LessThan or HVRVixxyAggregatorOperation.GreaterOrEqual or HVRVixxyAggregatorOperation.LessOrEqual;
                if (isComparison) operation.style.width = operation.style.minWidth = LongOperationWidth;
                operation.tooltip = "The result is 1 when true, and 0 when false." + (isComparison ? "" : " Any value other than 0 counts as true.");
            }
            row.Add(operation);

            if (step.HasOperand)
            {
                row.Add(Dropdown(OperandLabels, (int)step.operand, OperandWidth, picked => ChangeStep(index, "Change operand", (ref HVRVixxyAggregatorStep s) =>
                {
                    s.operand = (HVRVixxyAggregatorOperandKind)picked;
                    if (s.operand == HVRVixxyAggregatorOperandKind.Line) s.line = index - 1;
                })));
                AddOperand(row, index, step, stepSp);
            }
            else if (step.operation == HVRVixxyAggregatorOperation.Remap)
            {
                AddRemap(row, stepSp);
            }
            else if (step.operation == HVRVixxyAggregatorOperation.Curve)
            {
                row.Add(VUI.Bare(stepSp.FindPropertyRelative(nameof(HVRVixxyAggregatorStep.curve))));
            }
            else
            {
                row.Add(Spacer());
            }

            var result = new Label { name = StepResult + index };
            result.style.width = result.style.minWidth = ResultWidth;
            result.style.unityTextAlign = TextAnchor.MiddleRight;
            result.tooltip = "The result so far";
            _resultLabels.Add(result);
            row.Add(result);
            row.Add(VUI.Btn(HVR_EditorHelpers.CrossSymbol, () => Change("Remove step", () => My.steps = VAggregatorSteps.Remove(My.steps, index)), HVR_EditorHelpers.DeleteButtonWidth));

            if (step.CanBeUndefined)
            {
                var undefined = VUI.Row();
                undefined.style.marginLeft = HandleWidth + LineWidth + OperationWidth;
                undefined.Add(new Label(step.operation switch
                {
                    HVRVixxyAggregatorOperation.Divide => "When dividing by zero, the result is",
                    HVRVixxyAggregatorOperation.Tan => "At a quarter turn, the result is",
                    _ => "Outside -1 to 1, the result is"
                }));
                var field = VUI.Bare(stepSp.FindPropertyRelative(nameof(HVRVixxyAggregatorStep.whenUndefined)), NumberWidth);
                field.name = WhenUndefined + index;
                undefined.Add(field);
                container.Add(undefined);
            }
            return container;
        }

        private delegate void StepChange(ref HVRVixxyAggregatorStep step);

        private void ChangeStep(int index, string undoName, StepChange change) => Change(undoName, () => change(ref My.steps[index]));

        private static VisualElement Spacer()
        {
            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            return spacer;
        }

        private static DropdownField Dropdown(List<string> labels, int selected, float width, Action<int> onPicked, Func<string, string> menuPathOf = null)
        {
            // An avatar made with a newer version may have a value which is not in the list
            var dropdown = new DropdownField(labels, selected >= 0 && selected < labels.Count ? selected : -1, null, menuPathOf);
            dropdown.style.width = dropdown.style.minWidth = width;
            dropdown.RegisterValueChangedCallback(evt =>
            {
                var picked = labels.IndexOf(evt.newValue);
                if (picked >= 0) onPicked(picked);
            });
            return dropdown;
        }

        private void AddOperand(VisualElement row, int index, HVRVixxyAggregatorStep step, SerializedProperty stepSp)
        {
            switch (step.operand)
            {
                case HVRVixxyAggregatorOperandKind.Number:
                    row.Add(VUI.Bare(stepSp.FindPropertyRelative(nameof(HVRVixxyAggregatorStep.number)), NumberWidth));
                    row.Add(Spacer());
                    break;
                case HVRVixxyAggregatorOperandKind.Line:
                    var lines = Enumerable.Range(1, index).Select(line => $"Line {line}").ToList();
                    row.Add(Dropdown(lines, step.line, OperandWidth, picked => ChangeStep(index, "Change line", (ref HVRVixxyAggregatorStep s) => s.line = picked)));
                    row.Add(Spacer());
                    break;
                default:
                    AddAddress(row, stepSp.FindPropertyRelative(nameof(HVRVixxyAggregatorStep.address)), selected => ChangeStep(index, "Choose address", (ref HVRVixxyAggregatorStep s) =>
                    {
                        s.address = new HVRAddressSelector { path = selected };
                    }));
                    break;
            }
        }

        /// The same fields as in the other components, and the button which opens the list of addresses.
        private void AddAddress(VisualElement row, SerializedProperty addressSp, Action<string> onPicked)
        {
            var selector = VUI.AddressSelector(serializedObject, addressSp.propertyPath, true);
            selector.style.flexGrow = selector.style.flexShrink = 1;
            selector.style.flexBasis = 0;
            selector.style.minWidth = 40;
            row.Add(selector);

            Button pick = null;
            pick = VUI.Btn("", () => VAddressSelection.ShowInputs(pick.worldBound, Addresses, onPicked), HVR_EditorHelpers.PlusButtonWidth, tooltip: "Choose from the face tracking, viseme, measure and other addresses");
            // An arrow as a text needs another font, which Unity sometimes does not draw after compiling
            var arrow = new Image { image = EditorGUIUtility.IconContent("icon dropdown").image, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            arrow.style.flexGrow = 1;
            pick.Add(arrow);
            row.Add(pick);
        }

        private static void AddRemap(VisualElement row, SerializedProperty stepSp)
        {
            void Number(string property) => row.Add(VUI.Bare(stepSp.FindPropertyRelative(property), NumberWidth));

            Number(nameof(HVRVixxyAggregatorStep.fromMin));
            row.Add(new Label(".."));
            Number(nameof(HVRVixxyAggregatorStep.fromMax));
            row.Add(new Label("to"));
            Number(nameof(HVRVixxyAggregatorStep.toMin));
            row.Add(new Label(".."));
            Number(nameof(HVRVixxyAggregatorStep.toMax));
            var clamp = new Toggle { text = "Clamp", bindingPath = stepSp.FindPropertyRelative(nameof(HVRVixxyAggregatorStep.clamp)).propertyPath };
            clamp.tooltip = "The result never leaves the \"to\" range";
            row.Add(clamp);
            row.Add(Spacer());
        }

        /// Drag this to move the step. A line shows where it goes.
        private VisualElement Handle(int index)
        {
            var handle = new VisualElement { tooltip = "Drag to move this step" };
            handle.style.width = handle.style.minWidth = HandleWidth;
            handle.style.alignSelf = Align.Stretch;
            handle.style.justifyContent = Justify.Center;
            // Not a symbol as a text: it needs another font, which Unity sometimes does not draw after compiling
            for (var i = 0; i < 3; i++)
            {
                var line = new VisualElement { pickingMode = PickingMode.Ignore };
                line.style.width = 9;
                line.style.height = 1;
                line.style.marginTop = line.style.marginBottom = 1;
                line.style.backgroundColor = EditorGUIUtility.isProSkin ? new Color(0.65f, 0.65f, 0.65f) : new Color(0.35f, 0.35f, 0.35f);
                handle.Add(line);
            }
            var target = index;
            handle.RegisterCallback<PointerDownEvent>(evt =>
            {
                target = index;
                handle.CapturePointer(evt.pointerId);
                evt.StopPropagation();
            });
            handle.RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (!handle.HasPointerCapture(evt.pointerId)) return;
                target = 0;
                for (var i = 0; i < _rows.Count; i++)
                {
                    if (i != index && evt.position.y > _rows[i].worldBound.center.y) target++;
                }
                for (var i = 0; i < _rows.Count; i++)
                {
                    _rows[i].style.borderTopWidth = i == target && target < index ? 2 : 0;
                    _rows[i].style.borderBottomWidth = i == target && target > index ? 2 : 0;
                    _rows[i].style.borderTopColor = _rows[i].style.borderBottomColor = Color.cyan;
                }
            });
            handle.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (!handle.HasPointerCapture(evt.pointerId)) return;
                handle.ReleasePointer(evt.pointerId);
                MoveStep(index, target);
            });
            return handle;
        }

        internal void MoveStep(int from, int to)
        {
            if (from == to) return;
            Change("Move step", () => My.steps = VAggregatorSteps.Move(My.steps, from, to));
        }

        // ---------- inputs ----------

        /// Nothing tells which values these have: the user does.
        private VisualElement BuildUnrecognized(List<string> addresses)
        {
            var box = VUI.Box();
            box.Add(VUI.Bold("External input"));
            for (var i = 0; i < addresses.Count; i++)
            {
                var row = VUI.Row();
                row.name = UnrecognizedRow + i;
                row.Add(InputLabel(addresses[i]));
                box.Add(row);
                AddRangeFields(row, box, addresses[i], "from", "to");
            }
            return box;
        }

        private static Label InputLabel(string address)
        {
            var label = new Label(address) { tooltip = address };
            label.style.flexGrow = label.style.flexShrink = 1;
            label.style.flexBasis = 0;
            label.style.overflow = Overflow.Hidden;
            label.style.textOverflow = TextOverflow.Ellipsis;
            return label;
        }

        /// The range, and whether the input is synced. Only the inputs that the others cannot know have these.
        private void AddRangeFields(VisualElement row, VisualElement below, string address, string before, string between)
        {
            var range = ChosenRange(address);
            if (before != "") row.Add(new Label(before));
            row.Add(RangeField(address, range.min, true));
            row.Add(new Label(between));
            row.Add(RangeField(address, range.max, false));

            var synced = new Toggle { name = Synced, text = "Synced", value = !range.notSynced, tooltip = "When this is off, the others do not receive this input, unless a control or another calculated value has it synced." };
            synced.style.marginLeft = 6;
            synced.RegisterValueChangedCallback(evt => SetSynced(address, evt.newValue));
            row.Add(synced);

            var note = Note("");
            note.name = SyncedNote;
            below.Add(note);
            _syncedNotes.Add((address, note));
            RefreshSyncedNote(address, note);
        }

        /// Explains why an input is still synced when this does not need it to be.
        private void RefreshSyncedNote(string address, Label note)
        {
            var others = ChosenRange(address).notSynced ? VAggregatorChecks.OthersSyncing(My, address, Addresses) : new List<string>();
            SetText(note, others.Count > 0 ? $"Still synced by: {string.Join(", ", others)}" : "");
            note.style.display = others.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// As it was typed: the lowest one may be the second one, for example while only one of them was changed.
        private HVRVixxyAggregatorInputRange ChosenRange(string address)
        {
            var index = Array.FindIndex(My.inputRanges, existing => existing.address == address);
            return index >= 0 ? My.inputRanges[index] : HVRVixxyAggregatorInputRange.Find(My.inputRanges, address);
        }

        private static string RangeText(HVRVixxyAggregatorInputRange range) => $"{Text(range.min)} .. {Text(range.max)}";

        /// The sliders follow the ranges, which may have changed.
        private void RefreshTestRanges()
        {
            foreach (var (address, note) in _syncedNotes) RefreshSyncedNote(address, note);
            foreach (var (address, label) in _shownRanges) SetText(label, RangeText(Addresses.RangeOf(My, address)));
            foreach (var (address, _, slider) in _inputs)
            {
                if (slider == null) continue;
                var range = Addresses.RangeOf(My, address);
                slider.lowValue = Mathf.Max(range.min, -MaximumTest);
                slider.highValue = Mathf.Min(range.max, MaximumTest);
            }
        }

        private VisualElement BuildInputs()
        {
            var box = VUI.Box();
            box.Add(VUI.Bold("Test"));
            for (var i = 0; i < _bake.inputs.Length; i++) box.Add(BuildInput(i, _bake.inputs[i]));

            var row = VUI.Row();
            row.style.marginTop = 4;
            row.Add(VUI.Bold("Result"));
            row.Add(Spacer());
            _testResult = new Label { name = TestResult };
            _testResult.style.unityFontStyleAndWeight = FontStyle.Bold;
            row.Add(_testResult);
            box.Add(row);
            return box;
        }

        private VisualElement BuildInput(int index, string address)
        {
            var container = new VisualElement { name = InputRow + index };
            var range = Addresses.RangeOf(My, address);
            var row = VUI.Row();
            container.Add(row);
            row.Add(InputLabel(address));

            var value = new Label();
            value.style.width = value.style.minWidth = ResultWidth;
            value.style.unityTextAlign = TextAnchor.MiddleRight;
            Slider slider = null;
            if (!Application.isPlaying)
            {
                slider = new Slider(Mathf.Max(range.min, -MaximumTest), Mathf.Min(range.max, MaximumTest)) { name = InputTest + index, tooltip = "Move this to try the calculation. This is not saved." };
                slider.style.flexGrow = 1;
                slider.style.flexBasis = 0;
                slider.SetValueWithoutNotify(TestValues.TryGetValue(address, out var test) ? test : 0f);
                slider.RegisterValueChangedCallback(evt =>
                {
                    TestValues[address] = evt.newValue;
                    RefreshValues();
                });
                row.Add(slider);
            }
            row.Add(value);
            _inputs.Add((address, value, slider));

            // Its range is known, and it is always synced
            if (address.StartsWith(VAggregatorAddresses.FaceTrackingPrefix, StringComparison.Ordinal)) return container;

            var isUnrecognized = VAggregatorChecks.IsProvidedByNothing(address, Addresses);
            if (Addresses.IsNetworked(address) && !isUnrecognized)
            {
                AddRangeFields(row, container, address, "", "..");
            }
            else
            {
                var fixedRange = new Label(RangeText(range)) { tooltip = isUnrecognized ? "This range is chosen above." : "Everyone calculates this input, so it is not networked." };
                _shownRanges.Add((address, fixedRange));
                fixedRange.style.marginLeft = 8;
                row.Add(fixedRange);
            }

            return container;
        }

        private FloatField RangeField(string address, float value, bool isMinimum)
        {
            var field = new FloatField { value = value, isDelayed = true, tooltip = "The range of this input. It is sent to the others limited to this range." };
            field.style.width = field.style.minWidth = NumberWidth;
            field.RegisterValueChangedCallback(evt => SetRange(address, evt.newValue, isMinimum));
            return field;
        }

        internal void SetRange(string address, float value, bool isMinimum) => ChangeRange("Change range", address, (ref HVRVixxyAggregatorInputRange range) =>
        {
            if (isMinimum) range.min = value;
            else range.max = value;
        });

        internal void SetSynced(string address, bool isSynced) => ChangeRange("Change synced", address, (ref HVRVixxyAggregatorInputRange range) => range.notSynced = !isSynced);

        private delegate void RangeChange(ref HVRVixxyAggregatorInputRange range);

        private void ChangeRange(string undoName, string address, RangeChange change)
        {
            Change(undoName, () =>
            {
                var range = ChosenRange(address);
                change(ref range);
                var index = Array.FindIndex(My.inputRanges, existing => existing.address == address);
                if (index < 0) My.inputRanges = My.inputRanges.Append(range).ToArray();
                else My.inputRanges[index] = range;
            }, true); // Keeps the fields, to go from one to the other with Tab
        }

        // ---------- output ----------

        private VisualElement BuildOutput()
        {
            var box = VUI.Box();
            var header = VUI.Row();
            header.Add(VUI.Bold("Output"));
            header.Add(Spacer());
            _range = new Label { name = RangeLabel, tooltip = "The result always stays within this range, as long as the inputs stay within theirs." };
            header.Add(_range);
            box.Add(header);
            box.Add(VUI.AddressSelector(serializedObject, Path(nameof(HVRVixxyAggregatorVariable.output))));
            _outputNotes = new VisualElement();
            box.Add(_outputNotes);
            return box;
        }

        private void AddUsers(VisualElement parent)
        {
            var users = VAggregatorChecks.UsersOf(My, Addresses);
            if (users.Count == 0) return;

            var usedBy = new VisualElement { name = UsedBy };
            parent.Add(usedBy);
            usedBy.Add(new Label(users.Count == 1 ? "Used by:" : $"Used by {users.Count}:"));
            foreach (var (name, component, variable) in users)
            {
                var button = VUI.Btn(name, () =>
                {
                    if (component == Component)
                    {
                        _inspector.Select(Array.IndexOf(Component.variables, variable));
                        return;
                    }
                    Selection.activeObject = component.gameObject;
                    EditorGUIUtility.PingObject(component);
                });
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                usedBy.Add(button);
            }
        }

        private Vector2 ResultRange()
        {
            var ranges = Addresses.RangesOfLines(My);
            return ranges.Length > 0 ? ranges[ranges.Length - 1] : Vector2.zero;
        }

        // ---------- values ----------

        private HVRVixxyAggregatorCalculation Calculation => Application.isPlaying && Index < Component.Calculations.Length ? Component.Calculations[Index] : null;

        /// Shows the values of now: those of the avatar in Play Mode, those of the sliders in Edit Mode.
        internal void RefreshValues()
        {
            if (_inspector.target == null || Index >= Component.variables.Length || _bake == null || My.steps.Length != _resultLabels.Count) return;

            var calculation = Calculation;
            var isLive = calculation != null && calculation.InputValues.Length == _bake.inputs.Length && calculation.LineResults.Length == My.steps.Length;
            var inputs = isLive ? calculation.InputValues : _bake.inputs.Select(address => TestValues.TryGetValue(address, out var test) ? test : 0f).ToArray();
            // Every result is shown, including those of the steps which are skipped
            var lines = isLive ? calculation.EveryLine() : new float[My.steps.Length];
            if (!isLive) _bake.Evaluate(inputs, lines, true);

            for (var i = 0; i < _inputs.Count && i < inputs.Length; i++) SetText(_inputs[i].label, Text(inputs[i]));
            for (var i = 0; i < lines.Length; i++) SetText(_resultLabels[i], Text(lines[i]));
            if (_testResult != null) SetText(_testResult, Text(lines.Length > 0 ? lines[lines.Length - 1] : 0f));
            var range = ResultRange();
            SetText(_range, $"Result: {Text(range.x)} to {Text(range.y)}");
        }

        private static void SetText(Label label, string text)
        {
            if (label.text != text) label.text = text;
        }
    }
}
