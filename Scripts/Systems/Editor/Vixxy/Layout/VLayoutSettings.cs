using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HVR.Basis.Comms;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.UIElements;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace HVR.Vixxy.Editor
{
    internal class VLayoutSettings
    {
        private readonly HVRVixxyControl my;
        private readonly SerializedObject serializedObject;

        internal const string MeasuredByName = "measured-by";
        internal const string ComputedByName = "computed-by";

        private readonly HVRVixxyControlEditor _editor;
        private readonly List<HVRVixxyMenuItem> _outsideMenus = new();

        internal VLayoutSettings(HVRVixxyControlEditor editor)
        {
            _editor = editor;
            my = (HVRVixxyControl)editor.target;
            serializedObject = editor.serializedObject;

            var foundMenuItem = my.TryGetComponent<HVRVixxyMenuItem>(out _);
            if (!foundMenuItem)
            {
                var avatar = HVRCommsUtil.GetAvatar(my);
                if (avatar != null)
                {
                    _outsideMenus = avatar.GetComponentsInChildren<HVRVixxyMenuItem>(true)
                        .Where(menu => menu.control == my)
                        .ToList();
                }
            }
        }

        public VisualElement BuildSettings()
        {
            var root = new VisualElement();
            if (IsSliderMenuDriven()) root.Add(DefaultValueSlider());
            root.Add(new PropertyField(serializedObject.FindProperty(nameof(HVRVixxyControl.transition))));
            if (my.transition == HVRVixxyTransitionMode.Simplified)
            {
                root.Add(new PropertyField(serializedObject.FindProperty(nameof(HVRVixxyControl.transitionDuration)), HVRVixxyLocalizationPhrase.TransitionDurationLabel));
            }
            root.Add(VUI.Space());

            var measuredBy = _editor.MeasuredBy();
            if (measuredBy != null)
            {
                root.Add(VUI.Bold("The value of this control is measured."));
                var link = VUI.Btn($"Measured by {measuredBy.name}", () => Selection.activeObject = measuredBy.gameObject, tooltip: "Everyone measures this value, so it is not networked.");
                link.name = MeasuredByName;
                root.Add(link);
            }

            var computedBy = VAggregatorChecks.ComputedBy(my);
            if (computedBy != null)
            {
                root.Add(VUI.Bold("The value of this control is calculated from other values."));
                var link = VUI.Btn($"Calculated by {computedBy.name}", () => Selection.activeObject = computedBy.gameObject, tooltip: "Everyone computes this value, so it is not networked.");
                link.name = ComputedByName;
                root.Add(link);
            }

            var dependsOnCondition = my.TryGetComponent<HVRComponentCondition>(out var componentCondition);
            if (!_editor.IsSystemAddress())
            {
                var foundMenu = my.TryGetComponent<HVRVixxyMenuItem>(out var menu);
                var isMenuDriven = foundMenu || _outsideMenus.Count != 0;
                if (isMenuDriven)
                {
                    root.Add(VUI.Bold("This control is activated by a menu."));
                }
                foreach (var outsideMenu in _outsideMenus)
                {
                    root.Add(VUI.ReadOnlyObject(null, outsideMenu, typeof(HVRVixxyMenuItem)));
                }
                if (foundMenu)
                {
                    root.Add(VUI.ReadOnlyObject(null, menu, typeof(HVRVixxyMenuItem)));
                }

                var isControlNotDrivenByAnAddress = _outsideMenus.Count == 0 && !foundMenu && (!my.address.TryResolvePath(out var actualAddress) || HVRAddress.IsSystemAddressName(actualAddress));
                if (isControlNotDrivenByAnAddress)
                {
                    root.Add(VUI.Bold(dependsOnCondition ? "Should something else activate this control?" : "What activates this control?"));
                    root.Add(SelectAddressButton(-1f, "Select..."));
                    if (!dependsOnCondition)
                    {
                        root.Add(VUI.Help("This control is not activated by anything. Make sure you select one using the button above.", HelpBoxMessageType.Warning));
                    }
                }
                else if (!isMenuDriven)
                {
                    root.Add(VUI.Bold("This control is activated by an input."));
                    root.Add(ExistingAddress());
                }

                if (!dependsOnCondition)
                {
                    var add = VUI.Btn($"{HVR_EditorHelpers.PlusSymbol} Add component condition", () =>
                    {
                        var comp = Undo.AddComponent<HVRComponentCondition>(my.gameObject);
                        comp.priorities[0].output = 0f;
                        ComponentUtility.MoveComponentUp(comp);
                        _editor.Rebuild();
                    });
                    add.style.flexGrow = 1;
                    root.Add(add);
                }
            }
            else
            {
                root.Add(VUI.Bold("This control is activated by a special input."));
                root.Add(ExistingAddress());
            }
            if (dependsOnCondition)
            {
                root.Add(VUI.Bold("This control depends on a component condition."));
                root.Add(VUI.ReadOnlyObject(null, componentCondition, typeof(HVRComponentCondition)));
            }
            root.Add(VUI.Space());

            return root;
        }

        /// True if a menu item of type Slider is attached to this control (on the same object, or elsewhere in the avatar).
        private bool IsSliderMenuDriven()
        {
            if (my.TryGetComponent<HVRVixxyMenuItem>(out var menu) && menu.Presentation == HVRVixxyControlPresentation.Slider) return true;
            return _outsideMenus.Any(outside => outside != null && outside.Presentation == HVRVixxyControlPresentation.Slider);
        }

        /// A slider from the smallest to the largest choice value. A default value outside that range is shown at the nearest end of the
        /// slider but is never changed by building or refreshing it: only the user moving the slider writes to it.
        private VisualElement DefaultValueSlider()
        {
            var defaultValuePath = nameof(HVRVixxyControl.defaultValue);
            float Min() => my.choices.Length == 0 ? 0f : my.choices.Min(choice => choice.value);
            float Max() => my.choices.Length == 0 ? 1f : my.choices.Max(choice => choice.value);

            var slider = new Slider(HVRVixxyLocalizationPhrase.DefaultValueLabel, Min(), Max()) { showInputField = true };
            slider.SetValueWithoutNotify(serializedObject.FindProperty(defaultValuePath).floatValue); // Clamps what is shown, not what is stored
            var refreshing = false; // Changing the range can clamp the slider's value: that must not be written back
            slider.RegisterValueChangedCallback(evt =>
            {
                if (refreshing) return;
                serializedObject.Update();
                serializedObject.FindProperty(defaultValuePath).floatValue = evt.newValue;
                serializedObject.ApplyModifiedProperties();
            });
            slider.TrackSerializedObjectValue(serializedObject, _ =>
            {
                refreshing = true;
                slider.lowValue = Min();
                slider.highValue = Max();
                slider.SetValueWithoutNotify(serializedObject.FindProperty(defaultValuePath).floatValue);
                refreshing = false;
            });
            return slider;
        }

        private VisualElement ExistingAddress()
        {
            var row = VUI.Row();
            var label = new Label(my.address.TryResolvePath(out var actualAddress) ? actualAddress : "???");
            label.style.flexGrow = 1;
            row.Add(label);
            row.Add(SelectAddressButton(100f, "Select..."));
            row.Add(VUI.Btn(HVR_EditorHelpers.CrossSymbol, () =>
            {
                var prop = serializedObject.FindProperty(nameof(HVRVixxyControl.address));
                prop.FindPropertyRelative(nameof(HVRAddressSelector.path)).stringValue = "";
                prop.FindPropertyRelative(nameof(HVRAddressSelector.asset)).objectReferenceValue = null;
                serializedObject.ApplyModifiedProperties();
            }, HVR_EditorHelpers.DeleteButtonWidth));
            return row;
        }

        internal VisualElement BuildChoices()
        {
            var root = new VisualElement();
            var choicesSp = serializedObject.FindProperty(nameof(HVRVixxyControl.choices));
            var defaultValueSp = serializedObject.FindProperty(nameof(HVRVixxyControl.defaultValue));

            // The columns of the header and of the rows below it are the same cells, so that they line up.
            const float indexWidth = 30f, valueWidth = 44f, defaultWidth = 64f, moveWidth = 24f, deleteWidth = 26f;
            Label Header(string text)
            {
                var label = new Label(text);
                label.style.paddingLeft = 4;
                return label;
            }

            var header = VUI.Row();
            header.Add(VUI.Cell(indexWidth));
            header.Add(VUI.FlexCell(Header("Description")));
            header.Add(VUI.FlexCell(Header("Icon")));
            header.Add(VUI.Cell(valueWidth, Header("Value")));
            header.Add(VUI.Cell(defaultWidth + moveWidth * 2 + deleteWidth));
            root.Add(header);

            var count = choicesSp.arraySize;
            for (var choiceIndex = 0; choiceIndex < count; choiceIndex++)
            {
                var index = choiceIndex;
                var choiceSp = choicesSp.GetArrayElementAtIndex(choiceIndex);
                var valueSp = choiceSp.FindPropertyRelative(nameof(HVRVixxyChoiceControl.value));
                var valuePath = valueSp.propertyPath;

                var row = VUI.Row();
                row.Add(VUI.Cell(indexWidth, new Label($"#{choiceIndex + 1}")));
                row.Add(VUI.FlexCell(new PropertyField(choiceSp.FindPropertyRelative(nameof(HVRVixxyChoiceControl.title)), "")));
                row.Add(VUI.FlexCell(new PropertyField(choiceSp.FindPropertyRelative(nameof(HVRVixxyChoiceControl.icon)), "")));
                row.Add(VUI.Cell(valueWidth, new PropertyField(valueSp, "")));

                var defaultButton = VUI.Btn(HVRVixxyLocalizationPhrase.DefaultLabel, () =>
                {
                    serializedObject.FindProperty(nameof(HVRVixxyControl.defaultValue)).floatValue = serializedObject.FindProperty(valuePath).floatValue;
                    serializedObject.ApplyModifiedProperties();
                });
                void RefreshDefault()
                {
                    var isDefault = Mathf.Approximately(serializedObject.FindProperty(nameof(HVRVixxyControl.defaultValue)).floatValue, serializedObject.FindProperty(valuePath).floatValue);
                    if (isDefault) VUI.TintButton(defaultButton, HVRVixxyControlEditor.FilledColor);
                    else VUI.UntintButton(defaultButton);
                }
                RefreshDefault();
                row.TrackPropertyValue(defaultValueSp, _ => RefreshDefault());
                row.TrackPropertyValue(valueSp, _ => RefreshDefault());
                row.Add(VUI.Cell(defaultWidth, defaultButton));

                row.Add(VUI.Cell(moveWidth, VUI.Btn(HVR_EditorHelpers.ArrowUpSymbol, () => { _editor.MoveChoiceUp(index); _editor.Rebuild(); }, -1f, choiceIndex != 0)));
                row.Add(VUI.Cell(moveWidth, VUI.Btn(HVR_EditorHelpers.ArrowDownSymbol, () => { _editor.MoveChoiceDown(index); _editor.Rebuild(); }, -1f, choiceIndex != count - 1)));
                row.Add(VUI.Cell(deleteWidth, VUI.Btn(HVR_EditorHelpers.CrossSymbol, () => { _editor.RemoveChoice(index); _editor.Rebuild(); }, -1f, my.HasThreeOrMoreChoices)));
                root.Add(row);
            }

            var addRow = VUI.Row();
            addRow.Add(VUI.Cell(30f));
            var add = VUI.Btn($"{HVR_EditorHelpers.PlusSymbol} {HVRVixxyLocalizationPhrase.AddChoiceLabel}", () => { _editor.AddChoice(); _editor.Rebuild(); });
            add.style.flexGrow = 1;
            addRow.Add(add);
            addRow.Add(VUI.Cell(20f));
            root.Add(addRow);
            root.Add(VUI.Space());
            return root;
        }

        private Button SelectAddressButton(float width, string label)
        {
            Button button = null;
            button = VUI.Btn(label, () =>
            {
                VAddressSelection.Show(button.worldBound, HVRCommsUtil.GetAvatar(my), my, selected =>
                {
                    if (selected == VAddressSelection.MakeMenu)
                    {
                        var comp = Undo.AddComponent<HVRVixxyMenuItem>(my.gameObject);
                        ComponentUtility.MoveComponentUp(comp);
                        _editor.Rebuild();
                    }
                    else if (selected == VAddressSelection.MakeMenuNewGameObject)
                    {
                        var go = new GameObject($"{my.gameObject.name} Menu");
                        Undo.RegisterCreatedObjectUndo(go, HVRVixxyLocalizationPhrase.CreateMenuLabel);
                        go.transform.SetParent(my.transform);
                        go.transform.localPosition = Vector3.zero;
                        go.transform.localRotation = Quaternion.identity;
                        go.transform.localScale = Vector3.one;

                        var comp = Undo.AddComponent<HVRVixxyMenuItem>(go);
                        comp.control = my;

                        _outsideMenus.Add(comp);
                        EditorApplication.delayCall += () =>
                        {
                            EditorGUIUtility.PingObject(comp.gameObject);
                        };
                        _editor.Rebuild();
                    }
                    else if (selected == VAddressSelection.MakeComponentCondition)
                    {
                        if (!my.TryGetComponent<HVRComponentCondition>(out _))
                        {
                            var comp = Undo.AddComponent<HVRComponentCondition>(my.gameObject);
                            ComponentUtility.MoveComponentUp(comp);
                        }
                        _editor.Rebuild();
                    }
                    else if (selected == VAddressSelection.MakeAggregator)
                    {
                        CreateAggregator();
                    }
                    else
                    {
                        SetAddress(selected);
                    }
                });
            }, width);
            if (width <= 0f) button.style.flexGrow = 1;
            return button;
        }

        private void SetAddress(string address)
        {
            var prop = serializedObject.FindProperty(nameof(HVRVixxyControl.address));
            prop.FindPropertyRelative(nameof(HVRAddressSelector.path)).stringValue = address;
            prop.FindPropertyRelative(nameof(HVRAddressSelector.asset)).objectReferenceValue = null;
            serializedObject.ApplyModifiedProperties();
        }

        /// Adds an aggregator next to this control, with one value which activates this control.
        internal void CreateAggregator()
        {
            if (my.TryGetComponent<HVRVixxyAggregator>(out _)) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Calculate new values");
            var group = Undo.GetCurrentGroup();

            var aggregator = Undo.AddComponent<HVRVixxyAggregator>(my.gameObject);
            ComponentUtility.MoveComponentUp(aggregator);
            var address = VAggregatorAddresses.Of(aggregator).NewAddressFor(my.name);

            var aggregatorSerialized = new SerializedObject(aggregator);
            aggregatorSerialized.FindProperty(nameof(HVRVixxyAggregator.variables)).GetArrayElementAtIndex(0)
                .FindPropertyRelative(nameof(HVRVixxyAggregatorVariable.output)).FindPropertyRelative(nameof(HVRAddressSelector.path)).stringValue = address;
            aggregatorSerialized.ApplyModifiedProperties();
            serializedObject.Update();
            SetAddress(address);

            Undo.CollapseUndoOperations(group);
            _editor.Rebuild();
        }

        public VisualElement BuildAdvancedSettings()
        {
            var root = new VisualElement();
            root.Add(VUI.Help("These settings usually do not need to be changed, unless you are specifically instructed to do so.\nThe Address field can be left empty.", HelpBoxMessageType.Warning));
            root.Add(VUI.Space());

            root.Add(VUI.Bold(HVRVixxyLocalizationPhrase.ControlLabel));
            root.Add(VUI.AddressSelector(serializedObject, nameof(HVRVixxyControl.address)));

            var isMeasured = _editor.MeasuredBy() != null;
            var isComputed = VAggregatorChecks.ComputedBy(my) != null;
            if (isMeasured || isComputed || _editor.IsSystemAddress())
            {
                var toggle = new Toggle(serializedObject.FindProperty(nameof(HVRVixxyControl.networked)).displayName) { showMixedValue = true };
                toggle.SetEnabled(false);
                root.Add(toggle);

                root.Add(VUI.Help(isMeasured ? "Networking options are irrelevant for a measurement: everyone measures it."
                    : isComputed ? "Networking options are irrelevant for a calculated value: everyone computes it."
                    : "Networking options are irrelevant for this system address.", HelpBoxMessageType.Info));
            }
            else
            {
                root.Add(new PropertyField(serializedObject.FindProperty(nameof(HVRVixxyControl.networked))));
                if (my.networked)
                {
                    root.Add(new PropertyField(serializedObject.FindProperty(nameof(HVRVixxyControl.advancedNetworking))));
                    if (my.advancedNetworking == HVRVixxyNetworkingType.UpdatedExtremelyFrequently)
                    {
                        root.Add(VUI.Help(HVRVixxyLocalizationPhrase.MsgNetworkingUsesHighFrequency, HelpBoxMessageType.Warning));
                    }
                }
            }
            root.Add(VUI.Space());

            return root;
        }
    }

    internal class VAddressSelection : AdvancedDropdown
    {
        public const string MakeMenu = "make.menu";
        public const string MakeMenuNewGameObject = "make.menu_new_gameobject";
        public const string MakeComponentCondition = "make.component_condition";

        public const string MakeAggregator = "make.aggregator";

        private static readonly string[] Visemes = { "sil", "PP", "FF", "TH", "DD", "kk", "CH", "SS", "nn", "RR", "aa", "E", "ih", "oh", "ou", };
        internal static readonly string[] FaceTracking = { "BrowDownLeft", "BrowDownRight", "BrowInnerUp", "BrowInnerUpLeft", "BrowInnerUpRight", "BrowLowererLeft", "BrowLowererRight", "BrowOuterUpLeft", "BrowOuterUpRight", "BrowPinchLeft", "BrowPinchRight", "CheekPuffSuck", "CheekPuffSuckLeft", "CheekPuffSuckRight", "CheekSquintLeft", "CheekSquintRight", "EyeLeftX", "EyeLidLeft", "EyeLidRight", "EyeRightX", "EyeSquintLeft", "EyeSquintRight", "EyeY", "JawClench", "JawMandibleRaise", "JawOpen", "JawX", "JawZ", "LipFunnel", "LipFunnelLowerLeft", "LipFunnelLowerRight", "LipFunnelUpperLeft", "LipFunnelUpperRight", "LipPucker", "LipPuckerLowerLeft", "LipPuckerLowerRight", "LipPuckerUpperLeft", "LipPuckerUpperRight", "LipSuckCornerLeft", "LipSuckCornerRight", "LipSuckLower", "LipSuckLowerLeft", "LipSuckLowerRight", "LipSuckUpper", "LipSuckUpperLeft", "LipSuckUpperRight", "MouthClosed", "MouthCornerPullLeft", "MouthCornerPullRight", "MouthCornerSlantLeft", "MouthCornerSlantRight", "MouthDimpleLeft", "MouthDimpleRight", "MouthFrownLeft", "MouthFrownRight", "MouthLowerDownLeft", "MouthLowerDownRight", "MouthLowerX", "MouthPressLeft", "MouthPressRight", "MouthRaiserLower", "MouthRaiserUpper", "MouthSmileLeft", "MouthSmileRight", "MouthStretchLeft", "MouthStretchRight", "MouthTightenerLeft", "MouthTightenerRight", "MouthUpperDeepenLeft", "MouthUpperDeepenRight", "MouthUpperUpLeft", "MouthUpperUpRight", "MouthUpperX", "NasalConstrictLeft", "NasalConstrictRight", "NasalDilationLeft", "NasalDilationRight", "NeckFlexLeft", "NeckFlexRight", "NoseSneerLeft", "NoseSneerRight", "SoftPalateClose", "ThroatSwallow", "TongueArchY", "TongueOut", "TongueRoll", "TongueShape", "TongueTwistLeft", "TongueTwistRight", "TongueX", "TongueY" };
        internal static readonly string[] EyeTracking = { "EyeLeftX", "EyeRightX", "EyeY", "EyeLidLeft", "EyeLidRight", "EyeSquintLeft", "EyeSquintRight" };

        private readonly Component _contextNullable;
        private readonly Action<string> _onSelected;
        private readonly HVRVixxyControl _controlNullable;
        /// When set, this only lists the addresses which an aggregator can use as an input.
        private readonly VAggregatorAddresses _inputsNullable;

        public VAddressSelection(AdvancedDropdownState state, Component contextNullable, HVRVixxyControl controlNullable, Action<string> onSelected) : base(state)
        {
            _controlNullable = controlNullable;
            _contextNullable = contextNullable;
            _onSelected = onSelected;
            minimumSize = new Vector2(200, 300);
        }

        private VAddressSelection(AdvancedDropdownState state, VAggregatorAddresses inputs, Action<string> onSelected) : this(state, null, null, onSelected)
        {
            _inputsNullable = inputs;
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(HVRVixxyLocalizationPhrase.AddressesLabel);

            if (_inputsNullable == null)
            {
                root.AddChild(NewAdvancedDropdownItem(MakeMenu, HVRVixxyLocalizationPhrase.MenuItemLabel));
                root.AddChild(NewAdvancedDropdownItem(MakeMenuNewGameObject, HVRVixxyLocalizationPhrase.MenuItemNewGameObjectLabel));
                root.AddChild(NewAdvancedDropdownItem(MakeComponentCondition, HVRVixxyLocalizationPhrase.ComponentCondition));
                if (_controlNullable != null && !_controlNullable.TryGetComponent<HVRVixxyAggregator>(out _))
                {
                    root.AddChild(NewAdvancedDropdownItem(MakeAggregator, HVRVixxyLocalizationPhrase.CalculateNewValuesLabel));
                }
            }
            root.AddChild(CreateVisemeDropdown());
            root.AddChild(NewAdvancedDropdownItem(HVRAddress.System.User.VoiceGain.address, HVRVixxyLocalizationPhrase.VoiceGainLabel));
            root.AddChild(CreateFaceTrackingDropdown(HVRVixxyLocalizationPhrase.FaceTrackingLabel, FaceTracking));
            root.AddChild(CreateFaceTrackingDropdown(HVRVixxyLocalizationPhrase.EyeTrackingLabel, EyeTracking));
            if (_inputsNullable != null)
            {
                AddGroup(root, HVRVixxyLocalizationPhrase.Measurements, AddressesFrom(_inputsNullable, VAddressSource.Measure));
                AddGroup(root, HVRVixxyLocalizationPhrase.AggregatorsLabel, AddressesFrom(_inputsNullable, VAddressSource.Aggregator));
                AddGroup(root, HVRVixxyLocalizationPhrase.ControlsLabel, AddressesFrom(_inputsNullable, VAddressSource.Control));
            }
            if (_contextNullable != null)
            {
                var allApplicableTransforms = HVR_EditorHelpers.CollectAllNonEditorOnlyTransforms(_contextNullable.transform);

                var allMeasurements = allApplicableTransforms
                    .SelectMany(transform => transform.GetComponents<HVRMeasure>())
                    .ToList();

                AddGroup(root, HVRVixxyLocalizationPhrase.Measurements, HVR_VixxyUtil.FindAllMeasurementAddresses(allMeasurements));

                var results = new List<string>();
                foreach (var aggregator in allApplicableTransforms.SelectMany(transform => transform.GetComponents<HVRVixxyAggregator>()))
                {
                    foreach (var variable in aggregator.variables)
                    {
                        if (variable.output.TryResolvePath(out var address) && !results.Contains(address)) results.Add(address);
                    }
                }
                AddGroup(root, HVRVixxyLocalizationPhrase.AggregatorsLabel, results);
            }

            return root;
        }

        private static List<string> AddressesFrom(VAggregatorAddresses addresses, VAddressSource source)
        {
            return addresses.Known.Where(known => known.source == source).Select(known => known.address).ToList();
        }

        private static void AddGroup(AdvancedDropdownItem root, string label, List<string> addresses)
        {
            if (addresses.Count == 0) return;

            addresses.Sort();
            var parent = new AdvancedDropdownItem(label);
            foreach (var address in addresses)
            {
                parent.AddChild(NewAdvancedDropdownItem(address, address));
            }
            root.AddChild(parent);
        }

        /// The items of the list, for tests.
        internal static AdvancedDropdownItem BuildFor(HVRVixxyControl control) => new VAddressSelection(new AdvancedDropdownState(), HVRCommsUtil.GetAvatar(control), control, null).BuildRoot();
        internal static AdvancedDropdownItem BuildInputs(VAggregatorAddresses inputs) => new VAddressSelection(new AdvancedDropdownState(), inputs, null).BuildRoot();

        private static AdvancedDropdownItem CreateVisemeDropdown()
        {
            var parent = new AdvancedDropdownItem(HVRVixxyLocalizationPhrase.VisemeLabel);
            foreach (var viseme in Visemes)
            {
                parent.AddChild(NewAdvancedDropdownItem(HVRAddress.System.User.Viseme.VisemeAddressPrefix + viseme, viseme));
            }

            return parent;
        }

        private static AdvancedDropdownItem CreateFaceTrackingDropdown(string label, string[] array)
        {
            var parent = new AdvancedDropdownItem(label);
            foreach (var ft in array)
            {
                parent.AddChild(NewAdvancedDropdownItem($"FT/v2/{ft}", ft));
            }

            return parent;
        }

        internal static AdvancedDropdownItem NewAdvancedDropdownItem(string name, string displayName)
        {
            var constructor = typeof(AdvancedDropdownItem).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string) },
                null);
            return (AdvancedDropdownItem)constructor.Invoke(new object[] { name, displayName });
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            _onSelected?.Invoke(item.name);
        }

        public static void Show(Rect buttonRect, Component contextNullable, HVRVixxyControl control, Action<string> onSelected)
        {
            var dropdown = new VAddressSelection(new AdvancedDropdownState(), contextNullable, control, onSelected);
            dropdown.Show(buttonRect);
        }

        internal static void ShowInputs(Rect buttonRect, VAggregatorAddresses inputs, Action<string> onSelected)
        {
            new VAddressSelection(new AdvancedDropdownState(), inputs, onSelected).Show(buttonRect);
        }
    }
}
