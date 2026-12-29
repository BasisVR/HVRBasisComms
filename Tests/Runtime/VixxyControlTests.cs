using System;
using System.Collections.Generic;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.LayeredControl;
using HVR.Vixxy;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// What a Vixxy control does with its value: choices, thresholds, transitions, which objects it affects, and what it refuses.
    /// How several controls share an object is in VixxyLayeredControlTests.
    public class VixxyControlTests
    {
        private readonly List<Object> _toDestroy = new();
        private GameObject _root;
        private GameObject _target;

        [SetUp]
        public void SetUp()
        {
            _root = New("Root", null);
            _target = New("Target", _root.transform);
            var orchestrator = VixxySetup.EnsureInitialized(_root.transform, false);
            orchestrator.VariableStore = AcquisitionService.SceneInstance.VariableStore;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _toDestroy) if (o != null) Object.DestroyImmediate(o);
            _toDestroy.Clear();
            foreach (var orchestrator in Object.FindObjectsByType<HVRVixxyOrchestrator>(FindObjectsInactive.Include)) Object.DestroyImmediate(orchestrator.gameObject);
            foreach (var layered in Object.FindObjectsByType<BasisLayeredControl>(FindObjectsInactive.Include)) Object.DestroyImmediate(layered);
        }

        // ---------- choices ----------

        [Test]
        public void ThreeChoices_BlendBetweenNeighbours_AndStopAtTheEnds()
        {
            var control = NewControl("Three", Subject(_target, Scale(1f, 2f, 4f)));
            control.choices = Choices(0f, 1f, 2f);
            Activate(control);

            Assert.AreEqual(1f, ScaleAt(control, 0f), 1e-4f);
            Assert.AreEqual(1.5f, ScaleAt(control, 0.5f), 1e-4f);
            Assert.AreEqual(2f, ScaleAt(control, 1f), 1e-4f);
            Assert.AreEqual(3f, ScaleAt(control, 1.5f), 1e-4f);
            Assert.AreEqual(4f, ScaleAt(control, 2f), 1e-4f);
            Assert.AreEqual(4f, ScaleAt(control, 100f), 1e-4f, "above the last choice");
            Assert.AreEqual(1f, ScaleAt(control, -100f), 1e-4f, "below the first choice");
        }

        [Test]
        public void ThreeChoices_AreOrderedByValue_NotByTheirPlaceInTheList()
        {
            var control = NewControl("Unordered", Subject(_target, Scale(4f, 1f, 2f)));
            control.choices = Choices(2f, 0f, 1f);
            Activate(control);

            Assert.AreEqual(1f, ScaleAt(control, 0f), 1e-4f);
            Assert.AreEqual(1.5f, ScaleAt(control, 0.5f), 1e-4f);
            Assert.AreEqual(3f, ScaleAt(control, 1.5f), 1e-4f);
            Assert.AreEqual(4f, ScaleAt(control, 2f), 1e-4f);
        }

        [Test]
        public void ADefaultValueWhichIsNotZero_IsAppliedAtStart()
        {
            var control = NewControl("Default on", Subject(_target, Scale(1f, 2f)));
            control.defaultValue = 1f;
            Activate(control);
            Assert.AreEqual(2f, _target.transform.localScale.x, 1e-4f);
        }

        [Test]
        public void TwoControlsWithTheSameAddress_FollowTheSameValue()
        {
            var other = New("Other", _root.transform);
            var first = NewControl("First", Subject(_target, Scale(1f, 2f)));
            var second = NewControl("Second", Subject(other, Scale(1f, 3f)));
            first.address = second.address = new HVRAddressSelector { path = "VixxyControlTests/Shared" };
            Activate(first);
            Activate(second);

            SetValue(first, 1f);
            Assert.AreEqual(2f, _target.transform.localScale.x, 1e-4f);
            Assert.AreEqual(3f, other.transform.localScale.x, 1e-4f);
        }

        // ---------- toggled objects ----------

        [TestCase(ActivationThreshold.Blended, true)]
        [TestCase(ActivationThreshold.Strict, false)]
        public void Threshold_DecidesWhetherAnObjectIsOnDuringATransition(ActivationThreshold threshold, bool onHalfway)
        {
            var control = Toggle(_target.transform, threshold, false, true);
            Assert.IsFalse(_target.activeSelf);
            SetValue(control, 0.5f);
            Assert.AreEqual(onHalfway, _target.activeSelf);
            SetValue(control, 1f);
            Assert.IsTrue(_target.activeSelf);
        }

        [Test]
        public void ThreeChoices_ToggleAnObjectOnlyForItsChoice()
        {
            var control = NewControl("Middle only");
            control.choices = Choices(0f, 1f, 2f);
            control.activations = new[] { new HVRVixxyActivation { component = _target.transform, threshold = ActivationThreshold.Strict, choices = new[] { false, true, false } } };
            Activate(control);

            foreach (var (value, expected) in new[] { (0f, false), (1f, true), (2f, false), (1f, true), (0f, false) })
            {
                SetValue(control, value);
                Assert.AreEqual(expected, _target.activeSelf, $"at {value}");
            }
        }

        [Test]
        public void AToggle_CanTurnOffAComponent_WithoutItsGameObject()
        {
            var collider = _target.AddComponent<BoxCollider>();
            var control = Toggle(collider, ActivationThreshold.Blended, true, false);
            Assert.IsTrue(collider.enabled);
            SetValue(control, 1f);
            Assert.IsFalse(collider.enabled);
            Assert.IsTrue(_target.activeSelf);
        }

        // ---------- interpolation ----------

        [Test]
        public void Quaternion_Spherical_TakesTheShortestWay_AndEuler_FollowsTheAngles()
        {
            var property = new HVRVixxyPropertyQuaternion
            {
                fullClassName = typeof(Transform).FullName, propertyName = "localRotation",
                choices = new[] { Vector3.zero, new Vector3(0f, 270f, 0f) },
                interpolation = HVRVixxyPropertyQuaternionInterpolation.Spherical
            };
            var control = NewControl("Rotate", Subject(_target, property));
            Activate(control);

            SetValue(control, 0.5f);
            AssertRotation(new Vector3(0f, -45f, 0f));
            property.interpolation = HVRVixxyPropertyQuaternionInterpolation.Euler;
            SetValue(control, 0f);
            SetValue(control, 0.5f);
            AssertRotation(new Vector3(0f, 135f, 0f));
        }

        [Test]
        public void Vector3_Spherical_KeepsItsLength()
        {
            var property = new HVRVixxyPropertyVector3
            {
                fullClassName = typeof(Transform).FullName, propertyName = "localPosition",
                choices = new[] { Vector3.right, Vector3.forward },
                interpolation = HVRVixxyPropertyVector3Interpolation.Spherical
            };
            var control = NewControl("Orbit", Subject(_target, property));
            Activate(control);

            SetValue(control, 0.5f);
            Assert.AreEqual(1f, _target.transform.localPosition.magnitude, 1e-4f);
            property.interpolation = HVRVixxyPropertyVector3Interpolation.Regular;
            SetValue(control, 0f);
            SetValue(control, 0.5f);
            Assert.AreEqual(Mathf.Sqrt(0.5f), _target.transform.localPosition.magnitude, 1e-4f);
        }

        [Test]
        public void BlendShape_IsBlended_AndRenderersWithoutItAreLeftOut()
        {
            var with = SkinnedRenderer("With", "Smile");
            var without = SkinnedRenderer("Without", "Frown");
            without.SetBlendShapeWeight(0, 12f);
            var property = new HVRVixxyPropertyFloat
            {
                fullClassName = typeof(SkinnedMeshRenderer).FullName, variant = HVRVixxyPropertyVariant.BlendShape, propertyName = "Smile",
                choices = new[] { 0f, 100f }
            };
            var subject = Subject(with.gameObject, property);
            subject.targets = new[] { with.gameObject, without.gameObject };
            var control = NewControl("Smile", subject);
            Activate(control);

            SetValue(control, 0.25f);
            Assert.AreEqual(25f, with.GetBlendShapeWeight(0), 1e-3f);
            Assert.AreEqual(12f, without.GetBlendShapeWeight(0), 1e-3f);
            Assert.AreEqual(1, property.FoundComponents.Count);
        }

        [Test]
        public void MaterialFloat_OfASkinnedMeshRenderer_AlsoReachesMeshRenderers()
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            _toDestroy.Add(material);
            var renderer = _target.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var authored = material.GetFloat("_Smoothness");
            var control = NewControl("Smoothness", Subject(_target, new HVRVixxyPropertyFloat
            {
                fullClassName = typeof(SkinnedMeshRenderer).FullName, variant = HVRVixxyPropertyVariant.MaterialProperty, propertyName = "_Smoothness",
                choices = new[] { 0.2f, 0.8f }
            }));
            Activate(control);

            SetValue(control, 0.5f);
            Assert.AreEqual(0.5f, renderer.sharedMaterial.GetFloat("_Smoothness"), 1e-4f);
            Assert.AreEqual(authored, material.GetFloat("_Smoothness"), 1e-6f, "the material of the project must not change");
        }

#if UNITY_EDITOR
        [TestCase("_Mode")]
        [TestCase("_OldMode")]
        public void MaterialFloat_IsRounded_OnlyWhenTheShaderDeclaresAnInteger(string propertyName)
        {
            // "Int" is an old name for a float, "Integer" is a true integer.
            var shader = UnityEditor.ShaderUtil.CreateShaderAsset("Shader \"Hidden/HVR/IntegerPropertyTest\" { Properties { _Mode (\"Mode\", Integer) = 0  _OldMode (\"Old Mode\", Int) = 0 } SubShader { Pass { } } }");
            _toDestroy.Add(shader);
            var material = new Material(shader);
            _toDestroy.Add(material);
            Assert.AreEqual(propertyName == "_Mode", material.HasInteger(propertyName), "the shader is not what this test needs");
            var renderer = _target.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var control = NewControl("Mode", Subject(_target, new HVRVixxyPropertyFloat
            {
                fullClassName = typeof(MeshRenderer).FullName, variant = HVRVixxyPropertyVariant.MaterialProperty, propertyName = propertyName,
                choices = new[] { 1f, 4f }
            }));
            Activate(control);

            float Read() => propertyName == "_Mode" ? renderer.sharedMaterial.GetInteger(propertyName) : renderer.sharedMaterial.GetFloat(propertyName);
            Assert.AreEqual(1f, Read());
            SetValue(control, 1f);
            Assert.AreEqual(4f, Read());
            SetValue(control, 0.6f); // 2.8 between the two choices
            Assert.AreEqual(propertyName == "_Mode" ? 3f : 2.8f, Read(), 1e-4f);
        }
#endif

        // ---------- transitions ----------

        [Test]
        public void SimplifiedTransition_TakesItsDuration_ThenStops()
        {
            var control = NewControl("Slow", Subject(_target, Scale(1f, 3f)));
            control.transition = HVRVixxyTransitionMode.Simplified;
            control.transitionDuration = 2f;
            Activate(control);
            AcquisitionService.SceneInstance.Submit(control.AddressId, 1f);

            var halfway = control.ApplyFilters(1f);
            Assert.IsTrue(halfway.actuatorNeedsUpdate);
            Assert.IsTrue(halfway.filterNeedsCheckNextTick);
            Assert.AreEqual(2f, ScaleNow(control), 1e-3f);

            var end = control.ApplyFilters(1f);
            Assert.IsTrue(end.actuatorNeedsUpdate);
            Assert.IsFalse(end.filterNeedsCheckNextTick);
            Assert.AreEqual(3f, ScaleNow(control), 1e-4f);

            Assert.IsFalse(control.ApplyFilters(1f).actuatorNeedsUpdate, "nothing left to do");
        }

        [Test]
        public void SimplifiedTransition_StartsAtTheDefaultValue_WithoutMoving()
        {
            var control = NewControl("Slow, on", Subject(_target, Scale(1f, 3f)));
            control.transition = HVRVixxyTransitionMode.Simplified;
            control.transitionDuration = 2f;
            control.defaultValue = 1f;
            Activate(control);
            Assert.AreEqual(3f, _target.transform.localScale.x, 1e-4f);
            Assert.IsFalse(control.ApplyFilters(0.1f).actuatorNeedsUpdate);
        }

        [Test]
        public void SimplifiedTransition_WithoutADuration_IsImmediate()
        {
            var control = NewControl("Instant", Subject(_target, Scale(1f, 3f)));
            control.transition = HVRVixxyTransitionMode.Simplified;
            control.transitionDuration = 0f;
            Activate(control);
            Assert.IsFalse(control.HasFilters());
            Assert.AreEqual(3f, ScaleAt(control, 1f), 1e-4f);
        }

        [Test]
        public void SmoothFilter_ReachesItsObjective_AndStops()
        {
            var filter = new HVRSmoothVixxyFilter { secondsPerUnit = 0.1f };
            filter.PrimeFilter(0f);
            var previous = 0f;
            for (var i = 0; i < 1000; i++)
            {
                var step = filter.TimeFilter(1f, 1f / 60f);
                Assert.GreaterOrEqual(step.result, previous);
                previous = step.result;
                if (step.needsCheckNextTick) continue;
                Assert.AreEqual(1f, step.result);
                return;
            }
            Assert.Fail("the filter never stopped, so its control would be applied on every frame");
        }

        [Test]
        public void MissingFilters_AreSkipped()
        {
            var control = NewControl("Newer version", Subject(_target, Scale(1f, 3f)));
            control.transition = HVRVixxyTransitionMode.Advanced;
            control.filters = new List<HVRVixxyFilterBase> { null };
            control.subjects[0].properties.Add(null);
            Activate(control);
            Assert.AreEqual(3f, ScaleAt(control, 1f), 1e-4f);
        }

        // ---------- which objects are affected ----------

        [Test]
        public void RecursiveSearch_AffectsTheChildren_ExceptTheExceptions()
        {
            var child = New("Child", _target.transform);
            var excluded = New("Excluded", _target.transform);
            var underExcluded = New("Under excluded", excluded.transform);
            var outside = New("Outside", _root.transform);
            var subject = Subject(null, Scale(1f, 2f));
            subject.selection = HVRVixxySelection.RecursiveSearch;
            subject.childrenOf = new[] { _target, null };
            subject.exceptions = new[] { excluded, null };
            var control = NewControl("Recursive", subject);
            Activate(control);

            CollectionAssert.AreEquivalent(new[] { _target, child, underExcluded }, subject.BakedObjects);
            SetValue(control, 1f);
            Assert.AreEqual(2f, child.transform.localScale.x, 1e-4f);
            Assert.AreEqual(1f, excluded.transform.localScale.x, 1e-4f);
            Assert.AreEqual(1f, outside.transform.localScale.x, 1e-4f);
        }

        [Test]
        public void Everything_StaysWithinTheAvatar()
        {
            var avatar = NewAvatar();
            var inside = New("Inside", avatar.transform);
            var excluded = New("Excluded", avatar.transform);
            var subject = Subject(null, Scale(1f, 2f));
            subject.selection = HVRVixxySelection.Everything;
            subject.exceptions = new[] { excluded };
            var control = NewAvatarControl(avatar, subject);

            CollectionAssert.Contains(subject.BakedObjects, inside);
            CollectionAssert.DoesNotContain(subject.BakedObjects, excluded);
            CollectionAssert.DoesNotContain(subject.BakedObjects, _target);
            SetValue(control, 1f);
            Assert.AreEqual(2f, inside.transform.localScale.x, 1e-4f);
            Assert.AreEqual(1f, _target.transform.localScale.x, 1e-4f, "not a part of this avatar");
        }

        [Test]
        public void TheRootOfTheAvatar_CannotBeTurnedOff()
        {
            var avatar = NewAvatar();
            var control = NewAvatarControl(avatar);
            control.activations = new[] { new HVRVixxyActivation { component = avatar.transform, choices = new[] { true, false } } };
            control.DebugOnly_ReBakeControl();

            Assert.AreEqual(HVRVixxyActivationBakeResult.CannotToggleRootGameObject, control.activations[0].BakeResult);
            SetValue(control, 1f);
            Assert.IsTrue(avatar.gameObject.activeSelf);
        }

        // ---------- what is refused ----------

        [Test]
        public void OnlyPermittedComponents_CanBeToggled()
        {
            var audio = _target.AddComponent<AudioSource>();
            var control = Toggle(audio, ActivationThreshold.Blended, true, false);
            Assert.AreEqual(HVRVixxyActivationBakeResult.TypeIsNotPermitted, control.activations[0].BakeResult);
            SetValue(control, 1f);
            Assert.IsTrue(audio.enabled);
        }

        [Test]
        public void AToggleWithoutAComponent_IsSkipped()
        {
            var control = Toggle(null, ActivationThreshold.Blended, true, false);
            Assert.AreEqual(HVRVixxyActivationBakeResult.ComponentOrGameObjectIsMissing, control.activations[0].BakeResult);
            Assert.DoesNotThrow(() => SetValue(control, 1f));
        }

        [TestCase("UnityEngine.AudioSource", "volume", nameof(HVRVixxyPropertyBakeResult.TypeIsNotPermitted))]
        [TestCase("UnityEngine.Transform", "eulerAngles", nameof(HVRVixxyPropertyBakeResult.PropertyAccessIsNotPermitted))]
        [TestCase("UnityEngine.BoxCollider", "center", nameof(HVRVixxyPropertyBakeResult.NoObjectsHasThatComponent))]
        [TestCase("Basis.Scripts.BasisSdk.Constraints.DoesNotExist", "weight", nameof(HVRVixxyPropertyBakeResult.TypeIsNotPermitted))]
        public void PropertiesWhichAreRefused(string type, string propertyName, string expected)
        {
            var property = Scale(1f, 2f);
            property.fullClassName = type;
            property.propertyName = propertyName;
            var control = NewControl("Refused", Subject(_target, property));
            Activate(control);

            Assert.AreEqual(expected, property.BakeResult.ToString());
            Assert.DoesNotThrow(() => SetValue(control, 1f));
        }

        [Test]
        public void Color32Properties_OfExistingAvatars_AreRefused_WithoutAffectingTheOthers()
        {
            var legacy = new HVRVixxyPropertyColor32
            {
                fullClassName = typeof(MeshRenderer).FullName, variant = HVRVixxyPropertyVariant.MaterialProperty, propertyName = "_BaseColor",
                choices = new Color32[] { Color.red, Color.blue }
            };
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            _toDestroy.Add(material);
            var renderer = _target.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var control = NewControl("Legacy", Subject(_target, legacy, Scale(1f, 2f)));
            Activate(control);

            Assert.AreEqual(HVRVixxyPropertyBakeResult.TypeOfPropertyValueIsNotPermitted, legacy.BakeResult);
            Assert.AreSame(legacy, control.subjects[0].properties[0], "it is not converted");
            Assert.AreEqual(2f, ScaleAt(control, 1f), 1e-4f);
            Assert.AreEqual(material.GetColor("_BaseColor"), renderer.sharedMaterial.GetColor("_BaseColor"));
        }

        [Test]
        public void APropertyWithFewerChoicesThanTheControl_IsRefused()
        {
            var property = Scale(1f, 2f);
            var control = NewControl("Inconsistent", Subject(_target, property));
            control.choices = Choices(0f, 1f, 2f);
            Activate(control);

            Assert.AreEqual(HVRVixxyPropertyBakeResult.InconsistentNumberOfChoices, property.BakeResult);
            Assert.DoesNotThrow(() => SetValue(control, 2f));
        }

        [Test]
        public void MissingObjects_AreSkipped()
        {
            var destroyed = New("Destroyed", _root.transform);
            var subject = Subject(_target, Scale(1f, 2f));
            subject.targets = new[] { null, destroyed, _target };
            Object.DestroyImmediate(destroyed);
            var control = NewControl("Missing", subject);
            Activate(control);

            CollectionAssert.AreEqual(new[] { _target }, subject.BakedObjects);
            Assert.AreEqual(2f, ScaleAt(control, 1f), 1e-4f);
        }

        // ---------- failures ----------

        [TestCase("Speed: {0:0.0}", "Speed: 1.0")]
        [TestCase("{oops", "{oops")]
        [TestCase("{7}", "{7}")]
        public void Text_ShowsTheValue_AndIsKeptAsIsWhenItIsNotAValidFormat(string written, string shown)
        {
            var label = _target.AddComponent<UnityEngine.UI.Text>();
            var control = NewControl("Text", Subject(_target, new HVRVixxyPropertyString
            {
                fullClassName = typeof(UnityEngine.UI.Text).FullName, propertyName = "text", choices = new[] { "Off", written }
            }));
            Activate(control);

            Assert.AreEqual("Off", label.text);
            SetValue(control, 1f);
            Assert.AreEqual(shown, label.text);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NaN_IsIgnored(bool withTransition)
        {
            var control = NewControl("NaN", Subject(_target, Scale(1f, 2f)));
            if (withTransition)
            {
                control.transition = HVRVixxyTransitionMode.Advanced;
                control.filters = new List<HVRVixxyFilterBase> { new HVRSmoothVixxyFilter { secondsPerUnit = 0.1f } }; // It continues from its previous value.
            }
            Activate(control);
            void SetAndFinish(float value)
            {
                SetValue(control, value);
                if (withTransition) control.ApplyFilters(10f);
                control.Actuate();
                BasisLayeredControl.SimulateAll();
            }

            SetAndFinish(0.5f);
            Assert.AreEqual(1.5f, _target.transform.localScale.x, 1e-4f);
            SetAndFinish(float.NaN);
            Assert.AreEqual(1.5f, _target.transform.localScale.x, 1e-4f, "keeps the last value");
            Assert.AreEqual(0.5f, AcquisitionService.SceneInstance.VariableStore.GetValue(control.AddressId), 1e-4f);
            SetAndFinish(1f);
            Assert.AreEqual(2f, _target.transform.localScale.x, 1e-4f, "the next values still work");
        }

        [Test]
        public void Text_ShowsTheValue_AtEveryChoice()
        {
            const string format = "{0:0.0} {1:0}% {2:0.0}";
            var label = _target.AddComponent<UnityEngine.UI.Text>();
            var control = NewControl("Text", Subject(_target, new HVRVixxyPropertyString
            {
                fullClassName = typeof(UnityEngine.UI.Text).FullName, propertyName = "text", choices = new[] { format, format, format }
            }));
            control.choices = Choices(0f, 1f, 2f);
            Activate(control);

            Assert.AreEqual("0.0 0% 0.0", label.text, "first choice");
            SetValue(control, 0.5f);
            Assert.AreEqual("0.5 50% 0.5", label.text, "between two choices");
            SetValue(control, 1.9f);
            Assert.AreEqual("1.9 190% 0.9", label.text, "just before the last choice");
            SetValue(control, 2f);
            Assert.AreEqual("2.0 200% 1.0", label.text, "last choice");
        }

        [Test]
        public void Text_ShowsTheValue_WhenTheOtherChoiceHasNoOpacity()
        {
            var label = _target.AddComponent<UnityEngine.UI.Text>();
            label.text = "Original";
            var control = NewControl("Text", Subject(_target, new HVRVixxyPropertyString
            {
                fullClassName = typeof(UnityEngine.UI.Text).FullName, propertyName = "text", choices = new[] { "", "{0:0.0} {2:0.0}" }, opacities = new[] { 0f, 1f }
            }));
            Activate(control);

            Assert.AreEqual("Original", label.text);
            SetValue(control, 1f);
            Assert.AreEqual("1.0 1.0", label.text);
        }

        [Test]
        public void AControlWhichFails_DoesNotStopTheOthers_AndIsLoggedOnce()
        {
            var broken = Scale(1f, 2f);
            broken.interpolation = (HVRVixxyPropertyVector3Interpolation)99; // Data from a newer version, or damaged
            var other = New("Other", _root.transform);
            var first = NewControl("Broken", Subject(other, broken));
            var second = NewControl("Working", Subject(_target, Scale(1f, 2f)));
            foreach (var control in new[] { first, second }) control.gameObject.SetActive(true);

            var errors = 0;
            void WhenLogged(string message, string stackTrace, LogType type) { if (type == LogType.Error || type == LogType.Exception) errors++; }
            Application.logMessageReceived += WhenLogged;
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try
            {
                HVRCommsUpdateDriver.SimulateActuators();
                foreach (var value in new[] { 1f, 0f, 1f })
                {
                    AcquisitionService.SceneInstance.Submit(first.AddressId, value);
                    AcquisitionService.SceneInstance.Submit(second.AddressId, value);
                    HVRCommsUpdateDriver.SimulateActuators();
                    Assert.AreEqual(1f + value, _target.transform.localScale.x, 1e-4f, $"at {value}");
                }
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
                Application.logMessageReceived -= WhenLogged;
            }
            Assert.AreEqual(1, errors);
        }

        // ---------- choices edited in the inspector ----------

        [Test]
        public void EditingTheChoices_KeepsValuesAndOpacitiesTogether()
        {
            var property = new HVRVixxyPropertyFloat { choices = new[] { 1f, 2f, 3f }, opacities = new[] { 0.1f, 0.2f, 0.3f } };

            property.SwapChoiceIndices(0, 2);
            CollectionAssert.AreEqual(new[] { 3f, 2f, 1f }, property.choices);
            CollectionAssert.AreEqual(new[] { 0.3f, 0.2f, 0.1f }, property.opacities);

            property.RemoveChoiceAtIndex(1);
            CollectionAssert.AreEqual(new[] { 3f, 1f }, property.choices);
            CollectionAssert.AreEqual(new[] { 0.3f, 0.1f }, property.opacities);

            property.PruneArrays(3);
            CollectionAssert.AreEqual(new[] { 3f, 1f, 1f }, property.choices, "a new choice starts as a copy of the last one");
            CollectionAssert.AreEqual(new[] { 0.3f, 0.1f, 0.1f }, property.opacities);

            property.SwapChoiceIndices(0, 3);
            CollectionAssert.AreEqual(new[] { 3f, 1f, 1f }, property.choices, "out of range");
        }

        [Test]
        public void Optimizing_DropsTheAssetsOfRemovedChoices()
        {
            var materials = new Material[3];
            for (var i = 0; i < materials.Length; i++)
            {
                materials[i] = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                _toDestroy.Add(materials[i]);
            }
            var property = new HVRVixxyPropertyMaterial { choices = materials };
            var control = NewControl("Two choices left", Subject(_target, property));
            CollectionAssert.AreEquivalent(materials, control.ListAssets());

            control.OptimizePruneArrays();
            CollectionAssert.AreEquivalent(new[] { materials[0], materials[1] }, control.ListAssets());
        }

        // ---------- networking and addresses ----------

        [Test]
        public void SystemAddresses_AreNotNetworked()
        {
            var regular = NewControl("Regular");
            var system = NewControl("System");
            regular.networked = system.networked = true;
            regular.address = new HVRAddressSelector { path = "VixxyControlTests/Networked" };
            system.address = new HVRAddressSelector { path = HVRAddress.SystemAddressPrefix + "VixxyControlTests" };
            regular.gameObject.SetActive(true);
            system.gameObject.SetActive(true);
            Assert.IsTrue(regular.Networked);
            Assert.IsFalse(system.Networked);
        }

        [Test]
        public void GeneratedAddresses_DifferBetweenControlsOfTheSameObject()
        {
            var first = NewControl("Same");
            var second = first.gameObject.AddComponent<HVRVixxyControl>();
            second.networked = false;
            Activate(first);
            Assert.AreNotEqual(first.Address, second.Address);
            Assert.AreEqual(first.Address, first.CalculateAddress(), "the address must be the same every time: it is saved and networked");
        }

        [Test]
        public void ControlsOnObjectsWithTheSameName_DoNotShareTheirValue()
        {
            var controls = new HVRVixxyControl[4];
            for (var i = 0; i < 3; i++) controls[i] = NewControl("Same");
            // Inside the second one
            controls[3] = NewControl("Same");
            controls[3].transform.SetParent(controls[1].transform, false);
            foreach (var control in controls) Activate(control);

            var addresses = new HashSet<string>();
            foreach (var control in controls) Assert.IsTrue(addresses.Add(control.Address), control.Address);
            Assert.AreEqual($"Root/Same@{HVR_VixxyUtil.SimpleSha1("Root/Same")}+0", controls[0].Address, "the first one keeps the address it had before the others were told apart");
            StringAssert.StartsWith("Root/Same$1@", controls[1].Address);
            StringAssert.StartsWith("Root/Same$2@", controls[2].Address);
            StringAssert.StartsWith("Root/Same$1/Same@", controls[3].Address);

            SetValue(controls[1], 1f);
            for (var i = 0; i < 4; i++)
            {
                Tick(controls[i]);
                Assert.AreEqual(i == 1 ? 1f : 0f, controls[i].ActuatedValue, $"control {i}");
                Assert.AreEqual(controls[i].Address, controls[i].CalculateAddress());
            }
        }

        // ---------- menu item ----------

        [TestCase(HVRVixxyTitleSelection.UseObjectName, "Item", "")]
        [TestCase(HVRVixxyTitleSelection.UseCustomTitle, "Custom", "")]
        [TestCase(HVRVixxyTitleSelection.UseCustomTitleAndChoices, "Custom", "ON")]
        [TestCase(HVRVixxyTitleSelection.UseChoicesOnly, "ON", "")]
        public void MenuItem_Title(HVRVixxyTitleSelection selection, string title, string description)
        {
            var control = NewControl("Control");
            var item = New("Item", _root.transform).AddComponent<HVRVixxyMenuItem>();
            item.control = control;
            item.title = "Custom";
            item.titleSelection = selection;
            item.ApplyValue(1f);

            Assert.AreEqual(title, item.ResolveTitle());
            Assert.AreEqual(description, item.ResolveDescription());
        }

        // ---------- helpers ----------

        private GameObject New(string name, Transform parent)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            _toDestroy.Add(go);
            return go;
        }

        private static HVRVixxyChoiceControl[] Choices(params float[] values)
        {
            var result = new HVRVixxyChoiceControl[values.Length];
            for (var i = 0; i < values.Length; i++) result[i] = new HVRVixxyChoiceControl { title = $"Choice {i}", value = values[i] };
            return result;
        }

        private static HVRVixxyPropertyVector3 Scale(params float[] scales)
        {
            var result = new Vector3[scales.Length];
            for (var i = 0; i < scales.Length; i++) result[i] = Vector3.one * scales[i];
            return new HVRVixxyPropertyVector3 { fullClassName = typeof(Transform).FullName, variant = HVRVixxyPropertyVariant.Standard, propertyName = "localScale", choices = result };
        }

        private static HVRVixxySubject Subject(GameObject target, params HVRVixxyPropertyBase[] properties) => new HVRVixxySubject
        {
            selection = HVRVixxySelection.Normal,
            targets = target != null ? new[] { target } : Array.Empty<GameObject>(),
            childrenOf = Array.Empty<GameObject>(),
            exceptions = Array.Empty<GameObject>(),
            properties = new List<HVRVixxyPropertyBase>(properties)
        };

        /// Inactive until Activate runs its Awake.
        private HVRVixxyControl NewControl(string name, params HVRVixxySubject[] subjects)
        {
            var go = New(name, _root.transform);
            go.SetActive(false);
            var control = go.AddComponent<HVRVixxyControl>();
            control.networked = false;
            control.subjects = subjects;
            return control;
        }

        private HVRVixxyControl Toggle(Component component, ActivationThreshold threshold, bool atZero, bool atOne)
        {
            var control = NewControl("Toggle");
            control.activations = new[] { new HVRVixxyActivation { component = component, threshold = threshold, choices = new[] { atZero, atOne } } };
            Activate(control);
            return control;
        }

        private BasisAvatar NewAvatar()
        {
            var go = New("Avatar", null);
            go.SetActive(false);
            var avatar = go.AddComponent<BasisAvatar>();
            avatar.IsOwnedLocally = true; // Otherwise the orchestrator looks for the remote player wearing it
            go.SetActive(true);
            return avatar;
        }

        private HVRVixxyControl NewAvatarControl(BasisAvatar avatar, params HVRVixxySubject[] subjects)
        {
            var control = NewControl("On avatar", subjects);
            control.transform.SetParent(avatar.transform, false);
            control.gameObject.SetActive(true);
            control.OnHVRAvatarReady(true);
            Tick(control);
            return control;
        }

        private SkinnedMeshRenderer SkinnedRenderer(string name, string blendShape)
        {
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
            mesh.AddBlendShapeFrame(blendShape, 100f, new[] { Vector3.one, Vector3.one, Vector3.one }, null, null);
            _toDestroy.Add(mesh);
            var renderer = New(name, _root.transform).AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            return renderer;
        }

        private static void Activate(HVRVixxyControl control)
        {
            control.gameObject.SetActive(true);
            Tick(control);
        }

        private static void Tick(HVRVixxyControl control)
        {
            control.orchestrator.SimulateTick();
            BasisLayeredControl.SimulateAll();
        }

        private static void SetValue(HVRVixxyControl control, float value)
        {
            AcquisitionService.SceneInstance.Submit(control.AddressId, value);
            Tick(control);
        }

        private float ScaleAt(HVRVixxyControl control, float value)
        {
            SetValue(control, value);
            return _target.transform.localScale.x;
        }

        private float ScaleNow(HVRVixxyControl control)
        {
            control.Actuate();
            BasisLayeredControl.SimulateAll();
            return _target.transform.localScale.x;
        }

        private void AssertRotation(Vector3 expected) =>
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.Euler(expected), _target.transform.localRotation), 0.1f, $"rotation was {_target.transform.localRotation.eulerAngles}");
    }
}
