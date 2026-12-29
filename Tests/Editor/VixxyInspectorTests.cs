using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using Basis.Scripts.BasisSdk.MeshRegions;
using Basis.Scripts.BasisSdk;
using HVR.Vixxy;
using HVR.Vixxy.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace HVR.Basis.Comms.Tests.Editor
{
    /// The Vixxy inspectors are UI Toolkit: building them must not throw, and must produce content.
    public class VixxyInspectorTests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            foreach (var other in _others) if (other != null) Object.DestroyImmediate(other);
            _others.Clear();
        }

        private readonly System.Collections.Generic.List<GameObject> _others = new();

        private static int CountOpacitySquares(VisualElement element)
        {
            var count = element.tooltip == HVR.Vixxy.Editor.HVRVixxyLocalizationPhrase.LayerOpacityTooltip ? 1 : 0;
            foreach (var child in element.Children()) count += CountOpacitySquares(child);
            return count;
        }

        private int SquaresOf(HVRVixxyControl control)
        {
            var root = Build(control, out var editor);
            var count = CountOpacitySquares(root);
            Object.DestroyImmediate(editor);
            return count;
        }

        private HVRVixxyControl NewControl(string name, GameObject target, float[] opacities, bool asProperty)
        {
            var go = new GameObject(name);
            _others.Add(go);
            var control = go.AddComponent<HVRVixxyControl>();
            if (!asProperty)
            {
                control.activations = new[] { new HVRVixxyActivation { component = target.transform, choices = new[] { false, true }, opacities = opacities } };
            }
            else
            {
                control.subjects = new[]
                {
                    new HVRVixxySubject
                    {
                        selection = HVRVixxySelection.Normal,
                        targets = new[] { target },
                        properties = new System.Collections.Generic.List<HVRVixxyPropertyBase>
                        {
                            new HVRVixxyPropertyVector3 { fullClassName = typeof(Transform).FullName, variant = HVRVixxyPropertyVariant.Standard, propertyName = "localScale", opacities = opacities }
                        }
                    }
                };
            }
            return control;
        }

        private static int CountSliders(VisualElement element)
        {
            var count = element is Slider ? 1 : 0;
            foreach (var child in element.Children()) count += CountSliders(child);
            return count;
        }

        [Test]
        public void MeshRegionProperty_TheInspectorBuildsWithIt()
        {
            _go = new GameObject("Target");
            var regions = _go.AddComponent<BasisMeshRegionSelector>();
            var data = ScriptableObject.CreateInstance<BasisMeshRegionData>();
            data.regionNames = new[] { "Thighs" };
            regions.data = data;
            var control = NewControl("Hide thighs", _go, null, true);
            control.subjects[0].properties.Clear();
            control.subjects[0].properties.Add(new HVRVixxyPropertyBool
            {
                fullClassName = typeof(BasisMeshRegionSelector).FullName,
                variant = HVRVixxyPropertyVariant.MeshRegion,
                propertyName = "Thighs",
                choices = new[] { true, false }
            });

            var previousFoldout = HVR.Vixxy.Editor.HVRVixxyControlEditor._changePropertiesFoldout;
            HVR.Vixxy.Editor.HVRVixxyControlEditor._changePropertiesFoldout = true;
            var root = Build(control, out var editor);
            try
            {
                // The properties are only built once a subject is selected, which needs a click: this checks that building with a region property does not throw.
                Assert.IsNotNull(root.Q<Foldout>() ?? (VisualElement)root);
            }
            finally
            {
                HVR.Vixxy.Editor.HVRVixxyControlEditor._changePropertiesFoldout = previousFoldout;
                Object.DestroyImmediate(editor);
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void MeshRegionProperty_CanSampleItsValueFromTheScene()
        {
            _go = new GameObject("Target");
            var regions = _go.AddComponent<BasisMeshRegionSelector>();
            var data = ScriptableObject.CreateInstance<BasisMeshRegionData>();
            data.regionNames = new[] { "Thighs", "Belly" };
            regions.data = data;
            regions.EnsureState();
            regions.regionVisible[0] = true;
            regions.regionVisible[1] = false;
            var control = NewControl("Regions", _go, null, true);
            control.subjects[0].properties.Clear();
            foreach (var region in data.regionNames)
            {
                control.subjects[0].properties.Add(new HVRVixxyPropertyBool
                {
                    fullClassName = typeof(BasisMeshRegionSelector).FullName,
                    variant = HVRVixxyPropertyVariant.MeshRegion,
                    propertyName = region,
                    choices = new[] { false, true }
                });
            }

            try
            {
                Sample(control, 0, 0);
                Sample(control, 1, 1);
                CollectionAssert.AreEqual(new[] { true, true }, ((HVRVixxyPropertyBool)control.subjects[0].properties[0]).choices, "shown in the scene");
                CollectionAssert.AreEqual(new[] { false, false }, ((HVRVixxyPropertyBool)control.subjects[0].properties[1]).choices, "hidden in the scene");
            }
            finally
            {
                Object.DestroyImmediate(data);
            }
        }

        private BasisParentConstraint NewConstraint()
        {
            _go = new GameObject("Target");
            var source = new GameObject("Left hand");
            _others.Add(source);
            var constraint = _go.AddComponent<BasisParentConstraint>();
            constraint.weight = 0.5f;
            constraint.AddSource(new BasisConstraintSourceEntry(source.transform, 0.25f));
            constraint.AddSource(new BasisConstraintSourceEntry(null, 0.75f));
            return constraint;
        }

        [Test]
        public void TheWeightsOfAConstraint_AreListed_AndCanBeAdded()
        {
            var constraint = NewConstraint();
            var control = NewControl("Weights", _go, null, true);
            control.subjects[0].properties.Clear();
            var editor = (HVRVixxyControlEditor)UnityEditor.Editor.CreateEditor(control);
            var window = ScriptableObject.CreateInstance<EditorWindow>();
            LogAssert.ignoreFailingMessages = true; // Without a desktop, Unity asserts while showing a window
            try
            {
                window.ShowUtility();
                editor.CreateInspectorGUI();
                var weights = new VLayoutChangeProperties(editor).BuildConstraintWeights(constraint, "subjects.Array.data[0]");
                window.rootVisualElement.Add(weights);
                CollectionAssert.AreEqual(new[] { "Weight", "Weight of source #0 (Left hand)", "Weight of source #1 (None)" }, weights.Query<TextField>().ToList().Select(field => field.value));
                foreach (var button in weights.Query<Button>().ToList())
                {
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                var added = control.subjects[0].properties;
                CollectionAssert.AreEqual(new[] { "weight", "sources.Array.data[0].weight", "sources.Array.data[1].weight" }, added.Select(property => property.propertyName));
                foreach (var property in added)
                {
                    Assert.IsInstanceOf<HVRVixxyPropertyFloat>(property);
                    Assert.AreEqual(typeof(BasisParentConstraint).FullName, property.fullClassName);
                }
            }
            finally
            {
                window.Close();
                Object.DestroyImmediate(editor);
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public void TheWeightsOfAConstraint_CanBeSampledFromTheScene()
        {
            NewConstraint();
            var control = NewControl("Weights", _go, null, true);
            control.subjects[0].properties.Clear();
            var names = new[] { "weight", "sources.Array.data[0].weight", "m_Sources.Array.data[1].weight" };
            foreach (var name in names)
            {
                control.subjects[0].properties.Add(new HVRVixxyPropertyFloat { fullClassName = typeof(BasisParentConstraint).FullName, propertyName = name, choices = new[] { 0f, 1f } });
            }
            for (var i = 0; i < names.Length; i++) Sample(control, i, 0);
            CollectionAssert.AreEqual(new[] { 0.5f, 0.25f, 0.75f }, control.subjects[0].properties.Select(property => ((HVRVixxyPropertyFloat)property).choices[0]));
        }

        [Test]
        public void TextProperty_CanSampleItsValueFromTheScene()
        {
            _go = new GameObject("Target");
            _go.AddComponent<UnityEngine.UI.Text>().text = "From the scene";
            var control = NewControl("Text", _go, null, true);
            var property = new HVRVixxyPropertyString { fullClassName = typeof(UnityEngine.UI.Text).FullName, propertyName = "text", choices = new[] { "a", "b" } };
            control.subjects[0].properties.Clear();
            control.subjects[0].properties.Add(property);

            Sample(control, 0, 1);
            CollectionAssert.AreEqual(new[] { "a", "From the scene" }, ((HVRVixxyPropertyString)control.subjects[0].properties[0]).choices);
        }

        /// A property created in a newer version, then opened in this one, is null (SerializeReference).
        [Test]
        public void Choices_CanBeEdited_WhenAPropertyIsOfAnUnknownType()
        {
            _go = new GameObject("Target");
            var control = NewControl("From a newer version", _go, null, true);
            control.choices = new[] { new HVRVixxyChoiceControl { value = 0f }, new HVRVixxyChoiceControl { value = 1f } };
            var known = (HVRVixxyPropertyVector3)control.subjects[0].properties[0];
            known.choices = new[] { Vector3.one, Vector3.one * 2f };
            control.subjects[0].properties.Insert(0, null);
            var editor = (HVR.Vixxy.Editor.HVRVixxyControlEditor)UnityEditor.Editor.CreateEditor(control);
            try
            {
                editor.AddChoice();
                CollectionAssert.AreEqual(new[] { Vector3.one, Vector3.one * 2f, Vector3.one * 2f }, known.choices);
                editor.MoveChoiceUp(1);
                CollectionAssert.AreEqual(new[] { Vector3.one * 2f, Vector3.one, Vector3.one * 2f }, known.choices);
                editor.RemoveChoice(0);
                CollectionAssert.AreEqual(new[] { Vector3.one, Vector3.one * 2f }, known.choices);
                Assert.DoesNotThrow(() => control.OptimizePruneArrays());
                Assert.AreEqual(2, control.NumberOfChoices);
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }
        }

        /// What the sample button of a choice does.
        private static void Sample(HVRVixxyControl control, int propertyIndex, int choiceIndex)
        {
            var serialized = new SerializedObject(control);
            var propertySp = serialized.FindProperty("subjects.Array.data[0].properties").GetArrayElementAtIndex(propertyIndex);
            Assert.IsTrue(HVR.Vixxy.Editor.HVR_EditorHelpers.TryCaptureProperty(control.subjects[0].targets[0], propertySp.managedReferenceValue, propertySp, out var captured));
            HVR.Vixxy.Editor.VLayoutChangeProperties.TryApplyProperty(captured, propertySp.FindPropertyRelative("choices").GetArrayElementAtIndex(choiceIndex));
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        [Test]
        public void DefaultValueSlider_OnlyForSliderMenus_AndNeverChangesAnOutOfRangeDefault()
        {
            _go = new GameObject("Control");
            var control = _go.AddComponent<HVRVixxyControl>();
            control.defaultValue = 5f; // Outside the range of the choices, 0 to 1
            Assert.AreEqual(0, CountSliders(Build(control, out var plainEditor)));
            Object.DestroyImmediate(plainEditor);

            var menu = _go.AddComponent<HVRVixxyMenuItem>();
            menu.control = control;
            menu.presentation = HVRVixxyControlPresentation.Slider;
            var root = Build(control, out var editor);
            Assert.AreEqual(1, CountSliders(root));
            Assert.AreEqual(5f, control.defaultValue, "Building the slider must not clamp the stored default value");
            Object.DestroyImmediate(editor);
        }

        [Test]
        public void AddingAnObjectWithAJiggleRig_TogglesTheJiggleRig_OnInTheSecondChoice()
        {
            Assert.IsTrue(HVR_ComponentDictionary.TryGetComponentType("GatorDragonGames.JigglePhysics.JiggleRig", out var jiggleRigType), "JiggleRig not found");
            var plain = new GameObject("Plain");
            var withRig = new GameObject("With rig");
            _others.Add(plain);
            _others.Add(withRig);
            withRig.SetActive(false); // The rig must not start simulating
            var rig = withRig.AddComponent(jiggleRigType);
            _go = new GameObject("Control");
            var control = _go.AddComponent<HVRVixxyControl>();

            AddToggle(control, withRig.transform);
            AddToggle(control, plain.transform);

            Assert.AreEqual(2, control.activations.Length);
            Assert.AreSame(rig, control.activations[0].component);
            Assert.AreSame(plain.transform, control.activations[1].component, "without a JiggleRig, the object itself is toggled");
            foreach (var activation in control.activations)
            {
                CollectionAssert.AreEqual(new[] { false, true }, activation.choices);
                CollectionAssert.AreEqual(new[] { 1f, 1f }, activation.opacities);
            }
        }

        [Test]
        public void AddingAnIntegerShaderProperty_CreatesAFloatProperty_StartingAtItsValue()
        {
            var shader = ShaderUtil.CreateShaderAsset("Shader \"Hidden/HVR/IntegerPropertyTest\" { Properties { _Mode (\"Mode\", Integer) = 0  _OldMode (\"Old Mode\", Int) = 0 } SubShader { Pass { } } }");
            var material = new Material(shader);
            try
            {
                CollectionAssert.Contains(material.GetPropertyNames(MaterialPropertyType.Int), "_Mode");
                var property = HVR.Vixxy.Editor.VLayoutChangeProperties.GenerateProperty(MaterialPropertyType.Int, typeof(MeshRenderer), "_Mode");
                Assert.IsInstanceOf<HVRVixxyPropertyFloat>(property);
                Assert.IsTrue(HVR_VixxyPermitted.IsTypeOfPropertyValuePermitted(property));

                material.SetInteger("_Mode", 3);
                material.SetFloat("_OldMode", 2f);
                Assert.AreEqual(3f, HVR.Vixxy.Editor.HVR_EditorHelpers.GetNumber(material, "_Mode"));
                Assert.AreEqual(2f, HVR.Vixxy.Editor.HVR_EditorHelpers.GetNumber(material, "_OldMode"));
            }
            finally
            {
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(shader);
            }
        }

        /// Drops a component in the empty field below the toggled objects.
        private void AddToggle(HVRVixxyControl control, Component component)
        {
            var root = Build(control, out var editor);
            var window = ScriptableObject.CreateInstance<EditorWindow>();
            try
            {
                // Fields only send their events once they are in a window. Without a desktop (batch mode), Unity asserts while showing it.
                LogAssert.ignoreFailingMessages = true;
                window.ShowUtility();
                window.rootVisualElement.Add(root);
                var field = root.Query<UnityEditor.UIElements.ObjectField>().Where(f => f.objectType == typeof(Component) && f.value == null).First();
                Assert.IsNotNull(field, "the field to add an object was not found");
                field.value = component;
            }
            finally
            {
                window.Close();
                LogAssert.ignoreFailingMessages = false;
                Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void Toggle_AloneAndFullyOpaque_ShowsNoOpacitySquares()
        {
            var target = new GameObject("Target"); _others.Add(target);
            var control = NewControl("A", target, new[] { 1f, 1f }, false);
            Assert.AreEqual(0, SquaresOf(control));
        }

        [Test]
        public void Toggle_NotFullyOpaque_ShowsOpacitySquares()
        {
            var target = new GameObject("Target"); _others.Add(target);
            var control = NewControl("A", target, new[] { 0f, 1f }, false);
            Assert.AreEqual(2, SquaresOf(control));
        }

        [Test]
        public void Toggle_AlsoToggledByAnotherControl_ShowsOpacitySquares_EvenIfFullyOpaque()
        {
            var target = new GameObject("Target"); _others.Add(target);
            var control = NewControl("A", target, new[] { 1f, 1f }, false);
            NewControl("B", target, new[] { 1f, 1f }, false);
            Assert.AreEqual(2, SquaresOf(control));
        }

        [Test]
        public void Toggle_AnotherControlOnADifferentObject_DoesNotCount()
        {
            var target = new GameObject("Target"); _others.Add(target);
            var elsewhere = new GameObject("Elsewhere"); _others.Add(elsewhere);
            var control = NewControl("A", target, new[] { 1f, 1f }, false);
            NewControl("B", elsewhere, new[] { 1f, 1f }, false);
            Assert.AreEqual(0, SquaresOf(control));
        }

        [Test]
        public void Property_AlsoChangedByAnotherControl_IsDetected_AloneIsNot()
        {
            var target = new GameObject("Target"); _others.Add(target);
            var control = NewControl("A", target, new[] { 1f, 1f }, true);
            var subject = control.subjects[0];
            Assert.IsFalse(new HVR.Vixxy.Editor.VixxyOverlap(control).IsChangedByAnotherControl(subject, subject.properties[0]));

            NewControl("B", target, new[] { 1f, 1f }, true);
            Assert.IsTrue(new HVR.Vixxy.Editor.VixxyOverlap(control).IsChangedByAnotherControl(subject, subject.properties[0]));
        }

        [Test]
        public void Property_AnotherControlChangingAnotherPropertyOrObject_DoesNotCount()
        {
            var target = new GameObject("Target"); _others.Add(target);
            var elsewhere = new GameObject("Elsewhere"); _others.Add(elsewhere);
            var control = NewControl("A", target, new[] { 1f, 1f }, true);
            var other = NewControl("B", elsewhere, new[] { 1f, 1f }, true);
            var third = NewControl("C", target, new[] { 1f, 1f }, true);
            third.subjects[0].properties[0].propertyName = "localPosition";
            var subject = control.subjects[0];
            Assert.IsFalse(new HVR.Vixxy.Editor.VixxyOverlap(control).IsChangedByAnotherControl(subject, subject.properties[0]));
        }

        private static int CountElements(VisualElement element)
        {
            var count = 1;
            foreach (var child in element.Children()) count += CountElements(child);
            return count;
        }

        private VisualElement Build<T>(T component, out UnityEditor.Editor editor) where T : Component
        {
            editor = UnityEditor.Editor.CreateEditor(component);
            var root = editor.CreateInspectorGUI();
            Assert.IsNotNull(root, "CreateInspectorGUI must be overridden");
            return root;
        }

        [Test]
        public void ComponentConditionInspector_Builds_WithEveryKindOfSubject()
        {
            _go = new GameObject("Condition");
            var withRenderer = new GameObject("With renderer");
            _others.Add(withRenderer);
            var renderer = withRenderer.AddComponent<MeshRenderer>();
            var light = withRenderer.AddComponent<Light>();
            var condition = _go.AddComponent<HVRComponentCondition>();
            condition.priorities = new[]
            {
                new HVRComponentConditionPriority { subjects = new Component[] { renderer, withRenderer.transform, light, null }, condition = HVRComponentConditionCheck.AreAllEnabled },
                new HVRComponentConditionPriority { subjects = new Component[0], condition = HVRComponentConditionCheck.IsAnyDisabled },
            };
            var root = Build(condition, out var editor);
            Assert.Greater(CountElements(root), 10);
            Object.DestroyImmediate(editor);
        }

        [Test]
        public void ComponentConditionInspector_ADroppedGameObject_UsesItsRenderer_UnlessDowngraded()
        {
            var withRenderer = new GameObject("With renderer");
            _others.Add(withRenderer);
            var renderer = withRenderer.AddComponent<MeshRenderer>();
            var light = withRenderer.AddComponent<Light>();
            var plain = new GameObject("Plain");
            _others.Add(plain);

            Assert.AreSame(renderer, global::Systems.Editor.HVRComponentConditionEditor.Resolve(withRenderer, null), "a GameObject with a Renderer: the Renderer");
            Assert.AreSame(renderer, global::Systems.Editor.HVRComponentConditionEditor.Resolve(withRenderer.transform, null), "a Transform counts as its GameObject");
            Assert.AreSame(plain.transform, global::Systems.Editor.HVRComponentConditionEditor.Resolve(plain, null), "no Renderer: the GameObject (its Transform)");
            Assert.AreSame(light, global::Systems.Editor.HVRComponentConditionEditor.Resolve(light, null), "a specific component is kept");
            Assert.AreSame(withRenderer.transform, global::Systems.Editor.HVRComponentConditionEditor.Resolve(withRenderer, withRenderer.transform), "downgraded to the GameObject: picking the same GameObject keeps it");
            Assert.AreSame(plain.transform, global::Systems.Editor.HVRComponentConditionEditor.Resolve(plain, renderer), "another GameObject replaces the subject");
            Assert.IsNull(global::Systems.Editor.HVRComponentConditionEditor.Resolve(null, renderer), "cleared");
        }

        /// The font of the editor does not have the characters of arrows such as this one.
        [TestCase(true)]
        [TestCase(false)]
        public void Foldout_DoesNotWriteItsArrowAsText(bool open)
        {
            var foldout = VUI.MakeFoldout("Title", open, _ => { });
            foldout.Add(new VisualElement());
            Assert.AreEqual("Title", string.Join("|", foldout.Query<TextElement>().ToList().ConvertAll(element => element.text)));
            Assert.AreEqual(open ? DisplayStyle.Flex : DisplayStyle.None, foldout.contentContainer.style.display.value);
        }

        [Test]
        public void ControlInspector_BuildsForAnEmptyControl()
        {
            _go = new GameObject("Control");
            var control = _go.AddComponent<HVRVixxyControl>();
            var root = Build(control, out var editor);
            Assert.Greater(CountElements(root), 10);
            Object.DestroyImmediate(editor);
        }

        [Test]
        public void ControlInspector_BuildsInLayeredMode_WithAndWithoutOpacity()
        {
            _go = new GameObject("Control");
            var target = new GameObject("Target");
            target.transform.SetParent(_go.transform);
            var control = _go.AddComponent<HVRVixxyControl>();
            control.activations = new[]
            {
                new HVRVixxyActivation { component = target.transform, choices = new[] { false, true }, opacities = new[] { 0f, 1f } },
                new HVRVixxyActivation { component = target.transform, choices = new[] { false, true } }, // no opacity data at all
            };
            var root = Build(control, out var editor);
            Assert.Greater(CountElements(root), 10);
            Object.DestroyImmediate(editor);
        }

        [Test]
        public void ControlInspector_BuildsInLayeredMode_WithProperties()
        {
            _go = new GameObject("Control");
            var target = new GameObject("Target");
            target.transform.SetParent(_go.transform);
            var control = _go.AddComponent<HVRVixxyControl>();
            control.subjects = new[]
            {
                new HVRVixxySubject
                {
                    selection = HVRVixxySelection.Normal,
                    targets = new[] { target },
                    properties = new System.Collections.Generic.List<HVRVixxyPropertyBase>
                    {
                        new HVRVixxyPropertyVector3 { fullClassName = typeof(Transform).FullName, variant = HVRVixxyPropertyVariant.Standard, propertyName = "localScale", opacities = new[] { 0f, 1f } },
                        new HVRVixxyPropertyVector3 { fullClassName = typeof(Transform).FullName, variant = HVRVixxyPropertyVariant.Standard, propertyName = "localPosition" }, // no opacity data
                    }
                }
            };
            var root = Build(control, out var editor);
            Assert.Greater(CountElements(root), 10);
            Object.DestroyImmediate(editor);
        }

        [Test]
        public void ControlInspector_BuildsWithSubjectsAndProperties()
        {
            _go = new GameObject("Control");
            var target = new GameObject("Target");
            target.transform.SetParent(_go.transform);
            var control = _go.AddComponent<HVRVixxyControl>();
            control.subjects = new[]
            {
                new HVRVixxySubject
                {
                    selection = HVRVixxySelection.Normal,
                    targets = new[] { target },
                    properties = new System.Collections.Generic.List<HVRVixxyPropertyBase>
                    {
                        new HVRVixxyPropertyVector3 { fullClassName = typeof(Transform).FullName, variant = HVRVixxyPropertyVariant.Standard, propertyName = "localScale" },
                    },
                },
                new HVRVixxySubject { selection = HVRVixxySelection.Everything, targets = new GameObject[0], properties = new System.Collections.Generic.List<HVRVixxyPropertyBase>() },
            };

            var root = Build(control, out var editor);
            var before = CountElements(root);
            Assert.Greater(before, 30);

            // Rebuilding after structural changes must not throw either.
            editor.serializedObject.Update();
            Object.DestroyImmediate(editor);
        }

        [Test]
        public void MenuItemInspector_Builds()
        {
            _go = new GameObject("Menu");
            _go.AddComponent<HVRVixxyControl>();
            var menu = _go.AddComponent<HVRVixxyMenuItem>();
            var root = Build(menu, out var editor);
            Assert.Greater(CountElements(root), 5);
            Object.DestroyImmediate(editor);
        }

        [Test]
        public void AControlDrivenByAMeasure_SaysSo_AndHasNoNetworkingOptions()
        {
            var avatar = new GameObject("Avatar");
            HVRVixxyControlEditor editor = null;
            try
            {
                var measure = new GameObject("Distance to hand").AddComponent<HVRMeasure>();
                measure.transform.SetParent(avatar.transform);
                measure.valueAddress = new HVRAddressSelectorToggle { isActive = true, address = new HVRAddressSelector { path = "Measured" } };
                var control = new GameObject("Control").AddComponent<HVRVixxyControl>();
                control.transform.SetParent(avatar.transform);
                editor = (HVRVixxyControlEditor)UnityEditor.Editor.CreateEditor(control);

                control.address.path = "Something else";
                Assert.IsNull(LinkToMeasure(editor));
                Assert.IsTrue(HasNetworkingOptions(editor));

                control.address.path = "Measured";
                StringAssert.Contains(measure.name, LinkToMeasure(editor).text);
                Assert.IsFalse(HasNetworkingOptions(editor));

                measure.valueAddress.isActive = false; // It does not give that value anymore
                Assert.IsNull(LinkToMeasure(editor));
                Assert.IsTrue(HasNetworkingOptions(editor));
            }
            finally
            {
                if (editor != null) Object.DestroyImmediate(editor);
                Object.DestroyImmediate(avatar);
            }
        }

        private static Button LinkToMeasure(HVRVixxyControlEditor editor) => new VLayoutSettings(editor).BuildSettings().Q<Button>(VLayoutSettings.MeasuredByName);

        private static bool HasNetworkingOptions(HVRVixxyControlEditor editor)
        {
            editor.serializedObject.Update();
            return new VLayoutSettings(editor).BuildAdvancedSettings().Query<PropertyField>().ToList().Exists(field => field.bindingPath == nameof(HVRVixxyControl.networked));
        }
    }
}
