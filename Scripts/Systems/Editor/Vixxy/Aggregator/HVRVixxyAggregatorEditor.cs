using System;
using System.Collections.Generic;
using System.Linq;
using HVR.Basis.Comms.Editor;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace HVR.Vixxy.Editor
{
    /// The list of values, and below it the one which is selected, shown by a VAggregatorVariableEditor.
    [CustomEditor(typeof(HVRVixxyAggregator))]
    public class HVRVixxyAggregatorEditor : UnityEditor.Editor
    {
        internal const string Section = "variable";
        internal const string Title = "title";
        internal const string AddStepButton = "add-step";
        internal const string FormulaField = "formula";
        internal const string GenerateButton = "generate";
        internal const string EditButton = "edit";
        internal const string FormulaStatus = "formula-status";
        internal const string StepRow = "step-";
        internal const string StepResult = "step-result-";
        internal const string WhenUndefined = "when-undefined-";
        internal const string InputRow = "input-";
        internal const string InputTest = "input-test-";
        internal const string UnrecognizedRow = "unrecognized-";
        internal const string Synced = "synced";
        internal const string SyncedNote = "synced-note";
        internal const string TestResult = "test-result";
        internal const string RangeLabel = "result-range";
        internal const string UsedBy = "used-by";
        internal const string Issue = "issue";

        internal const string NoLongerMatches = "The steps are not the ones this formula gives. Edit it and generate again, or keep the steps as they are.";

        internal readonly List<VAggregatorVariableEditor> Sections = new();

        private HVRVixxyAggregator My => (HVRVixxyAggregator)target;
        private VisualElement _content;
        private VisualElement _detail;
        private VList _list;
        private readonly List<string> _labels = new();
        private int _selected; // -1 when none is

        public override VisualElement CreateInspectorGUI()
        {
            HVRAvatarCommsEditor.EnsureAvatarHasPrefab(My.transform);

            var root = new VisualElement();
            _content = new VisualElement();
            root.Add(_content);

            root.TrackSerializedObjectValue(serializedObject, _ => WhenChanged());
            root.RegisterCallback<AttachToPanelEvent>(_ => Undo.undoRedoPerformed += Rebuild);
            root.RegisterCallback<DetachFromPanelEvent>(_ => Undo.undoRedoPerformed -= Rebuild);
            VUI.Poll(root, () => Selected?.RefreshValues());

            Rebuild();
            return root;
        }

        private VAggregatorVariableEditor Selected => _selected >= 0 && _selected < Sections.Count ? Sections[_selected] : null;

        /// Builds the whole inspector again.
        internal void Rebuild()
        {
            if (_content == null || target == null) return;
            Sections.ForEach(section => section.Clear());
            _content.Clear();
            serializedObject.Update();

            // The ones which are kept remember what was typed in their test
            while (Sections.Count > My.variables.Length) Sections.RemoveAt(Sections.Count - 1);
            while (Sections.Count < My.variables.Length) Sections.Add(new VAggregatorVariableEditor(this, Sections.Count));
            if (_selected >= Sections.Count) _selected = Sections.Count - 1;

            if (Application.isPlaying) _content.Add(VUI.Help(HVRVixxyLocalizationPhrase.MsgCannotEditInPlayMode, HelpBoxMessageType.Warning));
            var addresses = VAggregatorAddresses.Of(My);
            UpdateLabels(addresses);
            _list = VUI.ReorderableList(serializedObject, nameof(HVRVixxyAggregator.variables), "Values", index => index < _labels.Count ? _labels[index] : "", _selected,
                index =>
                {
                    _selected = index;
                    FillDetail(VAggregatorAddresses.Of(My));
                },
                AddVariable, RemoveVariable, WhenMoved);
            _content.Add(_list);
            _content.Add(VUI.Space());
            _detail = new VisualElement();
            _content.Add(_detail);
            FillDetail(addresses);
        }

        /// Only the selected value has fields.
        private void FillDetail(VAggregatorAddresses addresses)
        {
            Sections.ForEach(section => section.Clear());
            _detail.Clear();
            for (var i = 0; i < Sections.Count; i++) Sections[i].Index = i;
            if (Selected == null) return;

            _detail.Add(Selected.Root); // First, as the fields are only created when binding them in a panel
            Selected.Rebuild(addresses);
        }

        /// The formula of each value, and whether something is wrong with it, as only one of them is shown.
        private void UpdateLabels(VAggregatorAddresses addresses)
        {
            _labels.Clear();
            foreach (var variable in My.variables)
            {
                var warning = VAggregatorChecks.Of(variable, addresses.For(variable)).Count > 0 ? "\u26A0 " : "";
                var formula = string.IsNullOrWhiteSpace(variable.formula) ? "" : $" = {variable.formula}";
                _labels.Add($"{warning}{VAggregatorVariableEditor.OutputOf(variable)}{formula}");
            }
        }

        internal void Select(int index)
        {
            _selected = index;
            Rebuild();
        }

        internal void WhenChanged()
        {
            if (target == null) return;
            if (Application.isPlaying) My.DebugOnly_ReBake();
            if (Sections.Count != My.variables.Length)
            {
                Rebuild();
                return;
            }
            var addresses = VAggregatorAddresses.Of(My);
            Selected?.WhenChanged(addresses);
            UpdateLabels(addresses); // After the formula was updated
            _list.Refresh();
        }

        /// Changes the component as one Undo step, then builds the inspector again, or only what is different when keepFields is true.
        internal void Change(string undoName, Action change, bool keepFields = false)
        {
            serializedObject.ApplyModifiedProperties();
            Undo.RecordObject(My, undoName);
            change();
            EditorUtility.SetDirty(My);
            PrefabUtility.RecordPrefabInstancePropertyModifications(My);
            if (keepFields)
            {
                serializedObject.Update();
                WhenChanged();
                return;
            }
            if (Application.isPlaying) My.DebugOnly_ReBake();
            Rebuild();
        }

        internal void AddVariable() => Change("Add value", () =>
        {
            My.variables = My.variables.Append(new HVRVixxyAggregatorVariable()).ToArray();
            _selected = My.variables.Length - 1;
        });

        internal void RemoveVariable(int index) => Change("Remove value", () =>
        {
            My.variables = My.variables.Where((_, i) => i != index).ToArray();
            Sections.RemoveAt(index);
        });

        /// The list already moved the value.
        private void WhenMoved(int from, int to)
        {
            var section = Sections[from];
            Sections.RemoveAt(from);
            Sections.Insert(to, section);
            _selected = to;
            var addresses = VAggregatorAddresses.Of(My);
            FillDetail(addresses);
            UpdateLabels(addresses);
            _list.Refresh();
        }

        internal static string Text(float value) => float.IsInfinity(value) ? value > 0f ? "\u221E" : "\u2212\u221E" : value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// The list of operations, to add a step.
    internal class VOperationSelection : AdvancedDropdown
    {
        private readonly Action<HVRVixxyAggregatorOperation> _onSelected;

        private VOperationSelection(Action<HVRVixxyAggregatorOperation> onSelected) : base(new AdvancedDropdownState())
        {
            _onSelected = onSelected;
            minimumSize = new Vector2(200, 400);
        }

        internal static void Show(Rect buttonRect, Action<HVRVixxyAggregatorOperation> onSelected) => new VOperationSelection(onSelected).Show(buttonRect);

        /// The items of the list, for tests.
        internal static AdvancedDropdownItem Build() => new VOperationSelection(null).BuildRoot();

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem("Steps");
            var categories = new Dictionary<string, AdvancedDropdownItem>();
            for (var i = 0; i < VAggregatorVariableEditor.Operations.Count; i++)
            {
                var name = VAggregatorVariableEditor.CategoryOf(VAggregatorVariableEditor.Operations[i]);
                if (!categories.TryGetValue(name, out var category))
                {
                    category = new AdvancedDropdownItem(name);
                    categories.Add(name, category);
                    root.AddChild(category);
                }
                category.AddChild(VAddressSelection.NewAdvancedDropdownItem(VAggregatorVariableEditor.Operations[i].ToString(), VAggregatorVariableEditor.OperationLabels[i]));
            }
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item) => _onSelected?.Invoke((HVRVixxyAggregatorOperation)Enum.Parse(typeof(HVRVixxyAggregatorOperation), item.name));
    }
}
