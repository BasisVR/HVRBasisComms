using System;
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk;
using HVR.Vixxy;
using HVR.Vixxy.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests.Editor
{
    /// The inspector of aggregators: what it shows, and what its buttons and fields do.
    public class VixxyAggregatorInspectorTests
    {
        private GameObject _avatar;
        private HVRVixxyAggregator _component;
        private HVRVixxyAggregatorEditor _inspector;
        /// The first value, and its part of the inspector.
        private HVRVixxyAggregatorVariable _my => _component.variables[0];
        private VAggregatorVariableEditor _editor => _inspector.Sections[0];
        private VisualElement _root;
        private EditorWindow _window;

        [SetUp]
        public void SetUp()
        {
            _avatar = new GameObject("Avatar");
            _avatar.AddComponent<BasisAvatar>();
            _component = NewAggregator("My aggregator", "Mine", "");
        }

        [TearDown]
        public void TearDown()
        {
            Close();
            Object.DestroyImmediate(_avatar);
            LogAssert.ignoreFailingMessages = false;
        }

        // ---------- how the component is shown ----------

        [Test]
        public void ItIsNamed_CalculateNewValues()
        {
            Assert.AreEqual("HVR Calculate New Values", ((AddComponentMenu)Attribute.GetCustomAttribute(typeof(HVRVixxyAggregator), typeof(AddComponentMenu))).componentMenu.Split('/').Last());
            StringAssert.StartsWith("HVR Calculate New Values", ObjectNames.GetInspectorTitle(_component));
        }

        [Test]
        public void ItsIcon_IsTheOneOfMeasure_AndIsHiddenInTheScene()
        {
            var measure = _component.gameObject.AddComponent<HVRMeasure>();
            Texture2D IconOf(MonoBehaviour component) => ((MonoImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(component)))).GetIcon();
            Assert.IsNotNull(IconOf(measure));
            Assert.AreEqual(IconOf(measure), IconOf(_component));
            foreach (var type in new[] { typeof(HVRMeasure), typeof(HVRVixxyAggregator) })
            {
                Assert.IsTrue(GizmoUtility.TryGetGizmoInfo(type, out var info), type.Name);
                Assert.IsTrue(info.hasIcon, type.Name);
                Assert.IsFalse(info.iconEnabled, type.Name);
            }
        }

        // ---------- names ----------

        [Test]
        public void EveryFaceTrackingNameOfThePicker_BecomesItsAddress()
        {
            var addresses = VAggregatorAddresses.Of(_component).For(_my);
            foreach (var name in VAddressSelection.FaceTracking.Concat(VAddressSelection.EyeTracking))
            {
                foreach (var typed in new[] { name, name.ToLowerInvariant(), name.ToUpperInvariant(), $"FT/v2/{name}", $"ft/V2/{name}" })
                {
                    var resolved = addresses.Resolve(new VAggregatorFormula.Name(typed, false));
                    Assert.AreEqual($"FT/v2/{name}", resolved.address, typed);
                    Assert.IsTrue(resolved.isKnown, typed);
                }
            }
        }

        [Test]
        public void VisemesAndVoiceGain_BecomeTheirAddress()
        {
            var addresses = VAggregatorAddresses.Of(_component).For(_my);
            foreach (var system in HVRAddress.System.All())
            {
                var name = system.address.Substring(system.address.LastIndexOf('/') + 1);
                Assert.AreEqual(system.address, addresses.Resolve(new VAggregatorFormula.Name(name, false)).address);
            }
            Assert.AreEqual("@System/User/VoiceGain", addresses.Resolve(new VAggregatorFormula.Name("voicegain", false)).address);
        }

        [Test]
        public void AddressesOfTheAvatar_AreFoundByTheirLastPart()
        {
            NewControl("Body/Weight", true);
            NewMeasure("Hand/Distance");
            NewAggregator("Other", "Results/Total", "JawOpen");
            var addresses = VAggregatorAddresses.Of(_component).For(_my);
            Assert.AreEqual("Body/Weight", Resolve(addresses, "weight").address);
            Assert.AreEqual("Hand/Distance", Resolve(addresses, "Distance").address);
            Assert.AreEqual("Results/Total", Resolve(addresses, "Total").address);
        }

        [Test]
        public void AnAmbiguousName_IsNotGuessed()
        {
            NewControl("Mine/JawOpen", true);
            var resolved = Resolve(VAggregatorAddresses.Of(_component).For(_my), "JawOpen");
            Assert.IsTrue(resolved.IsAmbiguous);
            CollectionAssert.AreEquivalent(new[] { "FT/v2/JawOpen", "Mine/JawOpen" }, resolved.suggestions);
            Assert.AreEqual("Mine/JawOpen", Resolve(VAggregatorAddresses.Of(_component).For(_my), "Mine/JawOpen").address, "the whole address is not ambiguous");
        }

        [Test]
        public void ANameWithTheExactCase_IsPreferred()
        {
            NewControl("One/Level", true);
            NewControl("Two/level", true);
            var addresses = VAggregatorAddresses.Of(_component).For(_my);
            Assert.AreEqual("One/Level", Resolve(addresses, "Level").address);
            Assert.AreEqual("Two/level", Resolve(addresses, "level").address);
            Assert.IsTrue(Resolve(addresses, "LEVEL").IsAmbiguous);
        }

        [Test]
        public void AnUnknownName_IsKept_WithTheClosestNames()
        {
            var addresses = VAggregatorAddresses.Of(_component).For(_my);
            var resolved = Resolve(addresses, "MouthLeft");
            Assert.AreEqual("MouthLeft", resolved.address);
            Assert.IsFalse(resolved.isKnown);
            CollectionAssert.Contains(resolved.suggestions, "FT/v2/MouthSmileLeft");
            Assert.IsTrue(resolved.suggestions.All(suggestion => suggestion.Contains("Mouth") && suggestion.EndsWith("Left")), string.Join(", ", resolved.suggestions));

            CollectionAssert.Contains(Resolve(addresses, "MouthSmilLeft").suggestions, "FT/v2/MouthSmileLeft");
            Assert.IsEmpty(Resolve(addresses, "SomethingElse").suggestions);
        }

        [Test]
        public void AQuotedName_IsExact()
        {
            var resolved = VAggregatorAddresses.Of(_component).For(_my).Resolve(new VAggregatorFormula.Name("JawOpen", true));
            Assert.AreEqual("JawOpen", resolved.address);
            Assert.IsFalse(resolved.isKnown);
        }

        [Test]
        public void EditorOnlyObjects_AreIgnored()
        {
            var control = NewControl("Mine/JawOpen", true);
            control.tag = "EditorOnly";
            Assert.AreEqual("FT/v2/JawOpen", Resolve(VAggregatorAddresses.Of(_component).For(_my), "JawOpen").address);
        }

        // ---------- ranges ----------

        [TestCase("JawOpen - MouthClosed", -1f, 1f)]
        [TestCase("JawOpen + MouthClosed", 0f, 2f)]
        [TestCase("JawX", -1f, 1f)]
        [TestCase("JawX - EyeY", -2f, 2f)]
        [TestCase("|JawX|", 0f, 1f)]
        [TestCase("|JawOpen + 1|", 1f, 2f)]
        [TestCase("|JawOpen - 3|", 2f, 3f)]
        [TestCase("JawX * JawZ", -1f, 1f)]
        [TestCase("JawOpen * -2", -2f, 0f)]
        [TestCase("remap(JawX, -1, 1, 0, 100)", 0f, 100f)]
        [TestCase("remap(JawOpen, 0, 0.5, 0, 1)", 0f, 2f)]
        [TestCase("remapClamped(JawOpen, 0, 0.5, 0, 1)", 0f, 1f)]
        [TestCase("remap(JawOpen, 0, 1, 1, 0)", 0f, 1f)]
        [TestCase("(JawOpen - MouthClosed) * (JawX + 1)", -2f, 2f)]
        [TestCase("aa", 0f, 1f)]
        [TestCase("ceil(JawX * 1.5)", -1f, 2f)]
        [TestCase("floor(JawX * 1.5)", -2f, 1f)]
        [TestCase("round(JawX * 1.2)", -1f, 1f)]
        [TestCase("floor(JawOpen / MouthClosed)", 0f, float.PositiveInfinity)]
        [TestCase("JawOpen / 2", 0f, 0.5f)]
        [TestCase("JawX / -2", -0.5f, 0.5f)]
        [TestCase("JawX / (MouthClosed + 1)", -1f, 1f)]
        [TestCase("(JawOpen + 1) / (MouthClosed + 1)", 0.5f, 2f)]
        [TestCase("JawOpen / 0", 0f, 0f)]
        [TestCase("JawOpen / MouthClosed", 0f, float.PositiveInfinity)]
        [TestCase("(JawOpen + 1) / MouthClosed", 0f, float.PositiveInfinity)]
        [TestCase("divide(JawOpen + 1, MouthClosed, 3)", 1f, float.PositiveInfinity)]
        [TestCase("divide(JawOpen, MouthClosed, -3)", -3f, float.PositiveInfinity)]
        [TestCase("JawX / MouthClosed", float.NegativeInfinity, float.PositiveInfinity)]
        [TestCase("JawOpen / JawX", float.NegativeInfinity, float.PositiveInfinity)]
        [TestCase("JawOpen / MouthClosed * 0", 0f, 0f)]
        [TestCase("remapClamped(JawX / MouthClosed, 0, 1, 0, 10)", 0f, 10f)]
        [TestCase("remap(JawX / MouthClosed, 0, 1, 4, 4)", 4f, 4f)]
        [TestCase("1 / (JawOpen / MouthClosed + 1)", 0f, 1f)]
        public void TheRangeOfTheResult_IsShown(string formula, float low, float high)
        {
            Open();
            Assert.IsTrue(_editor.Generate(formula));
            Assert.AreEqual($"Result: {HVRVixxyAggregatorEditor.Text(low)} to {HVRVixxyAggregatorEditor.Text(high)}", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
        }

        [Test]
        public void TheRange_UsesTheRangesOfOtherAggregators_AndMeasures()
        {
            NewAggregator("Other", "Difference", "JawOpen - MouthClosed");
            NewMeasure("Distance").remapTo = new Vector2(0f, 5f);
            Open();
            _editor.Generate("Difference * Distance");
            Assert.AreEqual("Result: -5 to 5", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
        }

        /// The result has to stay within the range which is shown, whatever the inputs.
        [Test]
        public void TheResult_NeverLeavesItsRange()
        {
            var random = new System.Random(5);
            foreach (var formula in new[] { "JawOpen - MouthClosed", "|JawX| * EyeY", "(JawX - JawOpen) * (EyeY + 0.5)", "remap(JawX * EyeY, -0.5, 0.5, 3, -2)", "remapClamped(|JawX - EyeY|, 0.5, 1, 0, 10) - JawOpen", "round(JawX * 3) - floor(EyeY * 2)", "ceil(JawX * 5) * 0.1", "JawOpen / MouthClosed", "divide(JawX - 0.5, EyeY, 7) * JawOpen", "(JawX + 3) / (EyeY - 2)", "1 / (JawOpen / MouthClosed + 1)", "|JawX| / (0 - JawOpen)", "JawX > 0.2 and not EyeY", "(JawX >= EyeY) * 3 - (JawOpen xor EyeY)", "JawOpen + 1 > MouthClosed or JawX" })
            {
                Open();
                _editor.Generate(formula);
                var addresses = VAggregatorAddresses.Of(_component).For(_my);
                var range = addresses.RangesOfLines(_my).Last();
                var bake = HVRVixxyAggregatorBake.Of(_my.steps);
                for (var i = 0; i < 500; i++)
                {
                    var inputs = bake.inputs.Select(input =>
                    {
                        var inputRange = addresses.RangeOf(_my, input);
                        return Mathf.Lerp(inputRange.min, inputRange.max, random.Next(4) == 0 ? random.Next(2) : (float)random.NextDouble());
                    }).ToArray();
                    var result = bake.Evaluate(inputs, new float[_my.steps.Length]);
                    Assert.That(result, Is.InRange(range.x - 1e-4f, range.y + 1e-4f), formula);
                }
                Close();
            }
        }

        [Test]
        public void Generating_SavesTheRangeOfSignedInputs_AndKeepsTheOnesAlreadyChosen()
        {
            NewControl("Level", true, -3f, 3f);
            _my.inputRanges = new[]
            {
                new HVRVixxyAggregatorInputRange { address = "FT/v2/JawZ", min = -0.5f, max = 0.5f },
                new HVRVixxyAggregatorInputRange { address = "No longer used", min = 0f, max = 9f }
            };
            Open();
            _editor.Generate("JawX + JawZ + JawOpen + Level");
            CollectionAssert.AreEquivalent(new[] { ("FT/v2/JawZ", -0.5f, 0.5f), ("FT/v2/JawX", -1f, 1f), ("Level", -3f, 3f) }, _my.inputRanges.Select(range => (range.address, range.min, range.max)).ToArray());
        }

        // ---------- formula field ----------

        [Test]
        public void Generating_WritesTheSteps_KeepsTheText_AndFreezesTheField()
        {
            Open();
            Assert.IsTrue(Find<TextField>(HVRVixxyAggregatorEditor.FormulaField).enabledSelf);
            Type("mouthsmileleft - MouthSmileRight");
            Click(HVRVixxyAggregatorEditor.GenerateButton);

            Assert.AreEqual("mouthsmileleft - MouthSmileRight", _my.formula);
            Assert.IsTrue(_my.formulaFrozen);
            CollectionAssert.AreEqual(new[] { "Start FT/v2/MouthSmileLeft", "Subtract FT/v2/MouthSmileRight" }, _my.steps.Select(VixxyAggregatorFormulaTests.Describe));
            Assert.IsFalse(Find<TextField>(HVRVixxyAggregatorEditor.FormulaField).enabledSelf);
            Assert.IsNull(Find<Button>(HVRVixxyAggregatorEditor.GenerateButton));
            Assert.IsNotNull(Find<VisualElement>(HVRVixxyAggregatorEditor.StepRow + 1));
        }

        [Test]
        public void Edit_UnfreezesTheField_AndKeepsTheSteps()
        {
            Open();
            _editor.Generate("JawOpen - JawX");
            Click(HVRVixxyAggregatorEditor.EditButton);
            Assert.IsFalse(_my.formulaFrozen);
            Assert.AreEqual(2, _my.steps.Length);
            Assert.IsTrue(Find<TextField>(HVRVixxyAggregatorEditor.FormulaField).enabledSelf);
            Assert.IsNotNull(Find<Button>(HVRVixxyAggregatorEditor.GenerateButton));
        }

        [Test]
        public void TypingAFormula_IsSaved_WithoutChangingTheSteps()
        {
            Open();
            Type("JawOpen - JawX");
            Assert.AreEqual("JawOpen - JawX", _my.formula);
            Assert.AreEqual(1, _my.steps.Length);
        }

        [Test]
        public void AMistake_DisablesTheButton_AndChangesNothing()
        {
            Open();
            Type("JawOpen - ");
            Assert.IsFalse(Find<Button>(HVRVixxyAggregatorEditor.GenerateButton).enabledSelf);
            StringAssert.Contains("missing at the end", StatusText());
            Assert.IsFalse(_editor.Generate("JawOpen - "));
            Assert.AreEqual(1, _my.steps.Length);
            Assert.IsFalse(_my.formulaFrozen);

            Type("JawOpen - JawX");
            Assert.IsTrue(Find<Button>(HVRVixxyAggregatorEditor.GenerateButton).enabledSelf);
        }

        [Test]
        public void TheStatus_ShowsWhatEachNameBecame()
        {
            Open();
            Type("jawopen - aa");
            StringAssert.Contains("jawopen \u2192 FT/v2/JawOpen", StatusText());
            StringAssert.Contains("aa \u2192 @System/User/Viseme/aa", StatusText());
        }

        [Test]
        public void AnUnknownName_CanStillBeUsed_AndSuggestionsReplaceIt()
        {
            Open();
            Type("MouthLeft - MouthRight");
            Assert.IsTrue(Find<Button>(HVRVixxyAggregatorEditor.GenerateButton).enabledSelf);
            StringAssert.Contains("Did you mean", StatusText());
            var suggestion = Find<VisualElement>(HVRVixxyAggregatorEditor.FormulaStatus).Query<Button>().Where(button => button.text == "FT/v2/MouthSmileLeft").First();
            Assert.IsNotNull(suggestion);
            Click(suggestion);
            Assert.AreEqual("\"FT/v2/MouthSmileLeft\" - MouthRight", _my.formula);
        }

        [Test]
        public void AnAmbiguousName_HasToBeChosen()
        {
            NewControl("Mine/JawOpen", true);
            Open();
            Type("JawOpen");
            Assert.IsFalse(Find<Button>(HVRVixxyAggregatorEditor.GenerateButton).enabledSelf);
            Assert.IsFalse(_editor.Generate("JawOpen"));
            Click(Find<VisualElement>(HVRVixxyAggregatorEditor.FormulaStatus).Query<Button>().Where(button => button.text == "Mine/JawOpen").First());
            Assert.IsTrue(_editor.Generate(_my.formula));
            Assert.AreEqual("Mine/JawOpen", _my.steps[0].address.path);
        }

        [Test]
        public void Generating_IsUndoneAtOnce()
        {
            Open();
            Undo.IncrementCurrentGroup();
            _editor.Generate("(JawOpen - JawX) * 2");
            Assert.AreEqual(3, _my.steps.Length);
            Undo.PerformUndo();
            Assert.AreEqual(1, _my.steps.Length);
            Assert.IsFalse(_my.formulaFrozen);
            Assert.IsEmpty(_my.inputRanges);
        }

        // ---------- steps ----------

        [Test]
        public void EveryOperation_CanBeAdded_AndHasARow()
        {
            Open();
            foreach (var label in new[] { "+ Add", "\u2212 Subtract", "\u00D7 Multiply", "\u00F7 Divide", "|x| Absolute", "Remap", "Curve", "Start", "Ceil", "Floor", "Round", "Cos", "Sin", "Tan", "Acos", "Asin", "Atan", "Repeat (floor mod)", "> Greater than", "< Less than", ">= Greater or equal to", "<= Less or equal to", "And", "Or", "Not", "Xor" }) AddStep(label);
            CollectionAssert.AreEqual(new[]
            {
                HVRVixxyAggregatorOperation.Start, HVRVixxyAggregatorOperation.Add, HVRVixxyAggregatorOperation.Subtract, HVRVixxyAggregatorOperation.Multiply, HVRVixxyAggregatorOperation.Divide,
                HVRVixxyAggregatorOperation.Absolute, HVRVixxyAggregatorOperation.Remap, HVRVixxyAggregatorOperation.Curve, HVRVixxyAggregatorOperation.Start,
                HVRVixxyAggregatorOperation.Ceil, HVRVixxyAggregatorOperation.Floor, HVRVixxyAggregatorOperation.Round,
                HVRVixxyAggregatorOperation.Cos, HVRVixxyAggregatorOperation.Sin, HVRVixxyAggregatorOperation.Tan,
                HVRVixxyAggregatorOperation.Acos, HVRVixxyAggregatorOperation.Asin, HVRVixxyAggregatorOperation.Atan, HVRVixxyAggregatorOperation.Repeat,
                HVRVixxyAggregatorOperation.GreaterThan, HVRVixxyAggregatorOperation.LessThan, HVRVixxyAggregatorOperation.GreaterOrEqual, HVRVixxyAggregatorOperation.LessOrEqual,
                HVRVixxyAggregatorOperation.And, HVRVixxyAggregatorOperation.Or, HVRVixxyAggregatorOperation.Not, HVRVixxyAggregatorOperation.Xor
            }, _my.steps.Select(step => step.operation));
            for (var i = 0; i < 27; i++) Assert.IsNotNull(Find<VisualElement>(HVRVixxyAggregatorEditor.StepRow + i));
            var remap = _my.steps[6];
            Assert.AreEqual((0f, 1f, 0f, 1f, true), (remap.fromMin, remap.fromMax, remap.toMin, remap.toMax, remap.clamp));
        }

        [Test]
        public void ChangingTheOperation_KeepsTheAddress()
        {
            Open();
            _editor.Generate("JawOpen - JawX");
            Row(1).Query<DropdownField>().First().value = "\u00D7 Multiply";
            Assert.AreEqual("Multiply FT/v2/JawX", VixxyAggregatorFormulaTests.Describe(_my.steps[1]));
        }

        [Test]
        public void AVariable_CanBecomeANumber_OrALine()
        {
            Open();
            _editor.Generate("JawOpen - JawX");
            Row(1).Query<DropdownField>().AtIndex(1).value = "Number";
            Assert.AreEqual(HVRVixxyAggregatorOperandKind.Number, _my.steps[1].operand);
            Row(1).Query<DropdownField>().AtIndex(1).value = "Line";
            Assert.AreEqual("Subtract line 1", VixxyAggregatorFormulaTests.Describe(_my.steps[1]));
            Row(1).Query<DropdownField>().AtIndex(1).value = "Address";
            Assert.AreEqual("Subtract FT/v2/JawX", VixxyAggregatorFormulaTests.Describe(_my.steps[1]));
        }

        [Test]
        public void TypingAnAddress_ChangesIt()
        {
            OpenWithFields();
            TypeAddress(0, "Something");
            Assert.AreEqual("Something", _my.steps[0].address.path);
            Assert.IsNotNull(Find<VisualElement>(HVRVixxyAggregatorEditor.InputRow + 0));
        }

        [Test]
        public void MovingAndRemovingSteps()
        {
            Open();
            _editor.Generate("(JawOpen - JawX) * (JawZ - 2)");
            _editor.MoveStep(3, 2);
            CollectionAssert.AreEqual(new[] { "Start FT/v2/JawOpen", "Subtract FT/v2/JawX", "Subtract 2", "Start FT/v2/JawZ", "Multiply line 2" }, _my.steps.Select(VixxyAggregatorFormulaTests.Describe));
            Undo.IncrementCurrentGroup(); // What Unity does between two clicks
            Click(Row(4).Query<Button>().Last());
            Assert.AreEqual(4, _my.steps.Length);
            Undo.PerformUndo();
            Assert.AreEqual(5, _my.steps.Length);
        }

        [Test]
        public void AnUnknownOperation_FromANewerVersion_DoesNotBreakTheInspector()
        {
            _my.steps = new[] { HVRVixxyAggregatorStep.New((HVRVixxyAggregatorOperation)99) };
            Open();
            Assert.IsNotNull(Row(0));
        }

        [Test]
        public void AnAddressAsset_IsShownAndUsed()
        {
            var asset = ScriptableObject.CreateInstance<HVRAddress>();
            asset.path = "FT/v2/JawX";
            _my.steps[0].address.asset = asset;
            OpenWithFields();
            Assert.AreEqual("FT/v2/JawX", VAggregatorFormulaInputs().Single());
            Assert.AreEqual(asset, Row(0).Q<ObjectField>().value);
            Object.DestroyImmediate(asset);
        }

        private string[] VAggregatorFormulaInputs() => HVRVixxyAggregatorBake.Of(_my.steps).inputs;

        // ---------- the formula follows the steps ----------

        [Test]
        public void ChangingAStep_ChangesTheFormula_WithShortNames()
        {
            Open();
            _editor.Generate("\"FT/v2/JawOpen\" - Unknown/Name * \"My value\" + aa");
            Assert.AreEqual("\"FT/v2/JawOpen\" - Unknown/Name * \"My value\" + aa", _my.formula, "what was typed is kept until then");
            AddStep("|x| Absolute");
            AssertFormula("|JawOpen - Unknown/Name * \"My value\" + aa|");
            Assert.IsTrue(_my.formulaFrozen);
        }

        [Test]
        public void AShortNameWhichWouldBeAmbiguous_IsNotUsed()
        {
            NewControl("Mine/JawOpen", true);
            Open();
            _editor.Generate("FT/v2/JawOpen - Mine/JawOpen");
            AddStep("|x| Absolute");
            AssertFormula("|FT/v2/JawOpen - Mine/JawOpen|");
        }

        [Test]
        public void StepsMadeByHand_GiveAFormula()
        {
            OpenWithFields();
            TypeAddress(0, "FT/v2/JawOpen");
            AssertFormula("JawOpen");
            AddStep("\u2212 Subtract");
            TypeAddress(1, "FT/v2/JawX");
            AssertFormula("JawOpen - JawX");
            Row(1).Query<DropdownField>().First().value = "\u00D7 Multiply";
            AssertFormula("JawOpen * JawX");
            Click(Row(1).Query<Button>().Last());
            Click(Row(0).Query<Button>().Last());
            AssertFormula("");
        }

        [Test]
        public void GeneratingWhatWasWritten_GivesTheSameSteps()
        {
            Open();
            _editor.Generate("(JawOpen - JawX) * (JawZ + 2)");
            AddStep("|x| Absolute");
            var steps = _my.steps;
            Click(HVRVixxyAggregatorEditor.EditButton);
            Click(HVRVixxyAggregatorEditor.GenerateButton);
            Assert.IsTrue(VAggregatorSteps.AreSame(steps, _my.steps));
            AssertFormula("|(JawOpen - JawX) * (JawZ + 2)|");
        }

        [Test]
        public void ADraft_StaysWhileTyping_AndOpening_ChangesNothing()
        {
            Open();
            _editor.Generate("JawOpen");
            Click(HVRVixxyAggregatorEditor.EditButton);
            Type("JawOpen - ");
            _inspector.WhenChanged();
            Open();
            _inspector.WhenChanged();
            Assert.AreEqual("JawOpen - ", _my.formula);
        }

        [Test]
        public void Undo_BringsBackTheStepsAndWhatWasTyped()
        {
            Open();
            _editor.Generate("jawopen * 2");
            Undo.IncrementCurrentGroup();
            AddStep("|x| Absolute");
            AssertFormula("|JawOpen * 2|");
            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            _inspector.Rebuild();
            AssertFormula("jawopen * 2");
        }

        [Test]
        public void UndoingAChangedNumber_ChangesTheFormulaBack()
        {
            Open();
            _editor.Generate("JawOpen * 2");
            Undo.IncrementCurrentGroup();
            var number = _inspector.serializedObject.FindProperty("variables.Array.data[0].steps").GetArrayElementAtIndex(1).FindPropertyRelative("number");
            number.floatValue = 3f;
            _inspector.serializedObject.ApplyModifiedProperties();
            _inspector.WhenChanged();
            AssertFormula("JawOpen * 3");
            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            _inspector.Rebuild();
            Assert.AreEqual(2f, _my.steps[1].number);
            AssertFormula("JawOpen * 2");
        }

        [Test]
        public void AFormulaWhichWouldBeTooLong_IsLeft_AndTheInspectorSaysSo()
        {
            Open();
            _editor.Generate("JawOpen");
            _my.steps = Enumerable.Range(0, 40).Select(i =>
            {
                var step = i == 0 ? _my.steps[0] : HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Add);
                if (i > 0) (step.operand, step.line) = (HVRVixxyAggregatorOperandKind.Line, i - 1);
                return step;
            }).ToArray();
            _inspector.WhenChanged();
            Assert.AreEqual("JawOpen", _my.formula);
            StringAssert.Contains(HVRVixxyAggregatorEditor.NoLongerMatches, StatusText());
        }

        private void AssertFormula(string expected)
        {
            Assert.AreEqual(expected, _my.formula);
            Assert.AreEqual(expected, Find<TextField>(HVRVixxyAggregatorEditor.FormulaField).value);
            StringAssert.DoesNotContain(HVRVixxyAggregatorEditor.NoLongerMatches, StatusText());
        }

        [Test]
        public void EveryKnownAddress_IsWrittenSoThatItMeansTheSameAddress()
        {
            NewControl("One/Level", true);
            NewControl("Two/level", true);
            NewControl("With spaces/and-symbols", true);
            NewControl("Jaw", true);
            var addresses = VAggregatorAddresses.Of(_component).For(_my);
            foreach (var known in addresses.Known)
            {
                var name = VAggregatorFormula.Parse(addresses.NameOf(known.address)).Names.Single();
                Assert.AreEqual(known.address, addresses.Resolve(name).address);
            }
        }

        // ---------- division ----------

        [Test]
        public void TheResultWhenDividingByZero_CanBeChosen()
        {
            Open();
            _editor.Generate("JawOpen / MouthClosed");
            Assert.AreEqual(0f, _my.steps[1].whenUndefined);
            Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0).value = 0.5f;
            Assert.AreEqual("0", Find<Label>(HVRVixxyAggregatorEditor.TestResult).text);

            var field = Row(HVRVixxyAggregatorEditor.WhenUndefined + 1).Q<FloatField>();
            field.value = 5f;
            _inspector.serializedObject.ApplyModifiedProperties();
            _inspector.WhenChanged();
            Assert.AreEqual(5f, _my.steps[1].whenUndefined);
            Assert.AreEqual("5", Find<Label>(HVRVixxyAggregatorEditor.TestResult).text);
            AssertFormula("divide(JawOpen, MouthClosed, 5)");
            Assert.AreSame(field, Row(HVRVixxyAggregatorEditor.WhenUndefined + 1).Q<FloatField>());

            Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 1).value = 0.25f;
            Assert.AreEqual("2", Find<Label>(HVRVixxyAggregatorEditor.TestResult).text);
        }

        [TestCase("acos")]
        [TestCase("asin")]
        [TestCase("tan")]
        public void TheResultWhenThereIsNone_CanBeChosen(string function)
        {
            Open();
            _editor.Generate($"{function}(JawOpen)");
            Row(HVRVixxyAggregatorEditor.WhenUndefined + 1).Q<FloatField>().value = 5f;
            _inspector.serializedObject.ApplyModifiedProperties();
            _inspector.WhenChanged();
            Assert.AreEqual(5f, _my.steps[1].whenUndefined);
            AssertFormula($"{function}(JawOpen, 5)");
        }

        /// The real results are compared with the range, so that this does not repeat how the range is calculated.
        [Test]
        public void TheRangeOfTrigonometry_IsTheOneOfItsResults([Values("cos", "sin", "acos", "asin", "atan", "tan")] string function,
            [Values(-7f, -1.4f, -0.5f, 0.2f, 2f)] float min, [Values(0.3f, 1f, 3f, 5f)] float length)
        {
            NewAggregator("Other", "Result", "FromOSC");
            Open();
            _editor.Generate($"{function}(FromOSC{(function is "acos" or "asin" or "tan" ? ", 4" : "")})");
            _my.inputRanges = new[] { new HVRVixxyAggregatorInputRange { address = "FromOSC", min = min, max = min + length } };
            var range = VAggregatorAddresses.Of(_component).For(_my).RangesOfLines(_my).Last();
            var bake = HVRVixxyAggregatorBake.Of(_my.steps);
            var lines = new float[2];
            var results = Enumerable.Range(0, 10001).Select(i => bake.Evaluate(new[] { min + length * i / 10000f }, lines)).ToList();
            if (range.y > 1000f)
            {
                Assert.AreEqual("tan", function);
                Assert.AreEqual((-10000f, 10000f), (range.x, range.y));
                Assert.LessOrEqual(results.Max(Mathf.Abs), 10001f);
                Assert.Greater(results.Max(Mathf.Abs), 500f);
                return;
            }
            Assert.AreEqual(results.Min(), range.x, 0.05f);
            Assert.AreEqual(results.Max(), range.y, 0.05f);
        }

        [TestCase("FromOSC > 1", 0f, 3f, 0f, 1f)]
        [TestCase("FromOSC > 1", 2f, 3f, 1f, 1f)]
        [TestCase("FromOSC > 1", 0f, 1f, 0f, 0f)]
        [TestCase("FromOSC >= 1", 0f, 1f, 0f, 1f)]
        [TestCase("FromOSC < 1", 1f, 3f, 0f, 0f)]
        [TestCase("FromOSC <= 1", -3f, 1f, 1f, 1f)]
        [TestCase("FromOSC and 0", 0f, 1f, 0f, 0f)]
        [TestCase("FromOSC and 1", 0f, 1f, 0f, 1f)]
        [TestCase("FromOSC and 1", 1f, 2f, 1f, 1f)]
        [TestCase("FromOSC or 1", 0f, 1f, 1f, 1f)]
        [TestCase("FromOSC xor 1", 1f, 2f, 0f, 0f)]
        [TestCase("not FromOSC", -1f, 1f, 0f, 1f)]
        [TestCase("not FromOSC", 0f, 0f, 1f, 1f)]
        [TestCase("repeat(FromOSC, 1)", 0f, 3f, 0f, 1f)]
        [TestCase("repeat(FromOSC, 1)", 0f, 0.5f, 0f, 0.5f)]
        [TestCase("repeat(FromOSC, 1)", 2.25f, 2.75f, 0.25f, 0.75f)]
        [TestCase("repeat(FromOSC, 1)", -0.5f, 0.5f, 0f, 1f)]
        [TestCase("repeat(FromOSC, -2)", -5f, 5f, 0f, 2f)]
        [TestCase("repeat(FromOSC, 0)", -5f, 5f, 0f, 0f)]
        [TestCase("repeat(10, FromOSC)", -3f, 2f, 0f, 3f)]
        public void TheRangeOfRepeatAndBooleans(string formula, float min, float max, float low, float high)
        {
            Open();
            _editor.Generate(formula);
            _my.inputRanges = new[] { new HVRVixxyAggregatorInputRange { address = "FromOSC", min = min, max = max } };
            Assert.AreEqual(new Vector2(low, high), VAggregatorAddresses.Of(_component).For(_my).RangesOfLines(_my).Last());
        }

        [Test]
        public void OnlyOperationsWhichCanBeUndefined_HaveThatField()
        {
            Open();
            _editor.Generate("JawOpen * 2");
            Assert.IsNull(Row(HVRVixxyAggregatorEditor.WhenUndefined + 1));
            Row(1).Query<DropdownField>().First().value = "Atan";
            Assert.IsNull(Row(HVRVixxyAggregatorEditor.WhenUndefined + 1));
            Row(1).Query<DropdownField>().First().value = "\u00F7 Divide";
            Assert.IsNotNull(Row(HVRVixxyAggregatorEditor.WhenUndefined + 1));
            Assert.AreEqual(HVRVixxyAggregatorOperation.Divide, _my.steps[1].operation);
            Assert.AreEqual("\u00F7 Divide", Row(1).Query<DropdownField>().First().value);
        }

        [Test]
        public void DividingByTheNumberZero_IsAWarning()
        {
            Open();
            _editor.Generate("JawOpen / 0");
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.DivisionByZero }, Issues(Row(1)));
            _my.steps[1].number = 2f;
            _inspector.WhenChanged();
            Assert.IsEmpty(Issues());
        }

        [Test]
        public void ANameWithSlashes_SaysHowToDivide()
        {
            Open();
            Type("JawOpen/JawX");
            StringAssert.Contains("put spaces around /", StatusText());
            Type("JawOpen / JawX");
            StringAssert.DoesNotContain("put spaces around /", StatusText());
        }

        [Test]
        public void AResultWithoutLimit_CanStillBeUsed()
        {
            NewAggregator("Other", "Ratio", "JawOpen / MouthClosed");
            Open();
            _editor.Generate("Ratio - 1");
            var slider = Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0);
            Assert.IsFalse(float.IsInfinity(slider.highValue));
            AddStep("Curve");
            Assert.AreEqual(0.5f, _my.steps.Last().curve.Evaluate(0.5f), 1e-3f);
        }

        // ---------- curves ----------

        [Test]
        public void ANewCurve_DoesNotChangeTheValue_OverItsWholeRange()
        {
            Open();
            _editor.Generate("(JawX - JawZ) * 3");
            AddStep("Curve");
            var curve = _my.steps.Last().curve;
            foreach (var value in new[] { -6f, -1.5f, 0f, 4f, 6f }) Assert.AreEqual(value, curve.Evaluate(value), 1e-3f);
            Assert.AreEqual("Result: -6 to 6", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
        }

        [Test]
        public void ChangingAStepToACurve_GivesItACurve()
        {
            Open();
            _editor.Generate("JawOpen * 2");
            Row(1).Query<DropdownField>().First().value = "Curve";
            Assert.IsTrue(_my.steps[1].HasCurve);
            Assert.IsEmpty(Issues());
        }

        [Test]
        public void GeneratingAgain_KeepsTheCurves()
        {
            Open();
            _editor.Generate("curve(JawOpen) + curve(MouthClosed)");
            Assert.AreEqual(2, _my.steps.Count(step => step.HasCurve));
            for (var i = 0; i < _my.steps.Length; i++)
            {
                if (_my.steps[i].HasCurve) _my.steps[i].curve = AnimationCurve.Constant(0f, 1f, i);
            }
            var expected = _my.steps.Where(step => step.HasCurve).Select(step => step.curve.Evaluate(0f)).ToArray();
            _inspector.WhenChanged();
            StringAssert.DoesNotContain(HVRVixxyAggregatorEditor.NoLongerMatches, StatusText(), "the shape of a curve is not part of the formula");

            _editor.Generate("|curve(JawOpen * 2) - curve(JawX)| + curve(JawZ)");
            var curves = _my.steps.Where(step => step.operation == HVRVixxyAggregatorOperation.Curve).Select(step => step.curve).ToList();
            Assert.AreEqual(3, curves.Count);
            CollectionAssert.AreEqual(expected, curves.Take(2).Select(curve => curve.Evaluate(0f)));
            Assert.AreEqual(0.5f, curves[2].Evaluate(0.5f), 1e-3f, "the new one does not change the value");
        }

        [Test]
        public void TheRangeOfACurve_IncludesItsHighestPoint()
        {
            Open();
            _editor.Generate("curve(JawOpen)");
            _my.steps[1].curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.123f, 5f), new Keyframe(1f, 1f), new Keyframe(2f, 50f));
            _inspector.WhenChanged();
            Assert.AreEqual("Result: 0 to 5", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
            Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0).value = 0.123f;
            Assert.AreEqual("5", Find<Label>(HVRVixxyAggregatorEditor.StepResult + 1).text);
        }

        [Test]
        public void ACurveWithoutPoints_IsAWarning()
        {
            Open();
            _editor.Generate("curve(JawOpen)");
            _my.steps[1].curve = new AnimationCurve();
            _inspector.WhenChanged();
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.EmptyCurve }, Issues(Row(1)));
        }

        // ---------- trying values ----------

        [Test]
        public void TheTestSliders_ShowTheResultOfEveryStep_AndAreNotSaved()
        {
            Open();
            _editor.Generate("|JawOpen - MouthClosed| * 100");
            EditorUtility.ClearDirty(_component);
            Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0).value = 0.25f;
            Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 1).value = 0.75f;
            CollectionAssert.AreEqual(new[] { "0.25", "-0.5", "0.5", "50" }, Enumerable.Range(0, 4).Select(i => Find<Label>(HVRVixxyAggregatorEditor.StepResult + i).text));
            Assert.AreEqual("50", Find<Label>(HVRVixxyAggregatorEditor.TestResult).text);
            Assert.IsFalse(EditorUtility.IsDirty(_component));
        }

        [Test]
        public void TheTestSliders_KeepTheirValue_WhenTheStepsChange()
        {
            Open();
            _editor.Generate("JawOpen");
            Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0).value = 0.25f;
            AddStep("|x| Absolute");
            Assert.AreEqual("0.25", Find<Label>(HVRVixxyAggregatorEditor.StepResult + 1).text);
        }

        [Test]
        public void ChangingARange_IsSaved()
        {
            NewControl("Level", true);
            Open();
            _editor.Generate("Level");
            Row(HVRVixxyAggregatorEditor.InputRow + 0).Query<FloatField>().Last().value = 2f;
            Assert.AreEqual(("Level", 0f, 2f), (_my.inputRanges[0].address, _my.inputRanges[0].min, _my.inputRanges[0].max));
            Assert.AreEqual("Result: 0 to 2", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
            Assert.AreEqual(2f, Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0).highValue);
        }

        [Test]
        public void InputsWhichAreNotNetworked_HaveNoRangeFields()
        {
            Open();
            _editor.Generate("aa");
            Assert.AreEqual(0, Row(HVRVixxyAggregatorEditor.InputRow + 0).Query<FloatField>().ToList().Count);
            StringAssert.Contains("0 .. 1", TextOf(Row(HVRVixxyAggregatorEditor.InputRow + 0)));
        }

        [Test]
        public void FaceTracking_ShowsNeitherItsRangeNorSynced()
        {
            Open();
            _editor.Generate("JawX");
            var row = Row(HVRVixxyAggregatorEditor.InputRow + 0);
            Assert.AreEqual(0, row.Query<FloatField>().ToList().Count);
            Assert.IsNull(row.Q<Toggle>(HVRVixxyAggregatorEditor.Synced));
            StringAssert.DoesNotContain("..", TextOf(row));
            var slider = Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0);
            Assert.AreEqual((-1f, 1f), (slider.lowValue, slider.highValue));
        }

        private FloatField[] UnrecognizedFields(int index) => Row(HVRVixxyAggregatorEditor.UnrecognizedRow + index).Query<FloatField>().ToList().ToArray();

        [Test]
        public void OnlyUnrecognizedInputs_AskForTheirRange()
        {
            NewControl("With a menu", true);
            NewControl("Without a menu", false);
            Open();
            _editor.Generate("\"With a menu\" + JawOpen + aa");
            Assert.IsNull(Find<VisualElement>(HVRVixxyAggregatorEditor.UnrecognizedRow + 0));

            _editor.Generate("\"With a menu\" + \"Without a menu\" + JawOpen + Unknown");
            StringAssert.Contains("Without a menu", TextOf(Row(HVRVixxyAggregatorEditor.UnrecognizedRow + 0)));
            StringAssert.Contains("Unknown", TextOf(Row(HVRVixxyAggregatorEditor.UnrecognizedRow + 1)));
            Assert.IsNull(Find<VisualElement>(HVRVixxyAggregatorEditor.UnrecognizedRow + 2));
            Assert.AreEqual(0, Row(HVRVixxyAggregatorEditor.InputRow + 3).Query<FloatField>().ToList().Count, "the fields are not there twice");
            StringAssert.Contains("0 .. 1", TextOf(Row(HVRVixxyAggregatorEditor.InputRow + 3)));
        }

        [Test]
        public void TheRangeOfAnUnrecognizedInput_IsFrom0To1_UntilItIsChosen()
        {
            Open();
            _editor.Generate("FromOSC * 2");
            var fields = UnrecognizedFields(0);
            Assert.AreEqual((0f, 1f), (fields[0].value, fields[1].value));
            Assert.AreEqual("Result: 0 to 2", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);

            // The first one is above the other until both are typed
            fields[0].value = 5f;
            fields[1].value = 10f;
            CollectionAssert.AreEqual(fields, UnrecognizedFields(0), "new fields would lose the focus");
            var range = _my.inputRanges.Single();
            Assert.AreEqual(("FromOSC", 5f, 10f), (range.address, range.min, range.max));
            Assert.AreEqual("Result: 10 to 20", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
            var slider = Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0);
            Assert.AreEqual((5f, 10f), (slider.lowValue, slider.highValue));
            StringAssert.Contains("5 .. 10", TextOf(Row(HVRVixxyAggregatorEditor.InputRow + 0)));

            // Kept when the steps change
            AddStep("|x| Absolute");
            Assert.AreEqual((5f, 10f), (UnrecognizedFields(0)[0].value, UnrecognizedFields(0)[1].value));
        }

        [Test]
        public void OnlyInputsWithARange_CanBeNotSynced()
        {
            NewMeasure("Measured");
            Open();
            NewControl("Level", true);
            _editor.Generate("FromOSC + Level + aa + Measured");
            Assert.AreEqual(2, _root.Query<Toggle>(HVRVixxyAggregatorEditor.Synced).ToList().Count);
            foreach (var row in new[] { HVRVixxyAggregatorEditor.UnrecognizedRow + 0, HVRVixxyAggregatorEditor.InputRow + 1 })
            {
                Assert.IsTrue(Row(row).Q<Toggle>(HVRVixxyAggregatorEditor.Synced).value, "synced by default");
            }
            Row(HVRVixxyAggregatorEditor.UnrecognizedRow + 0).Q<Toggle>(HVRVixxyAggregatorEditor.Synced).value = false;
            var range = _my.inputRanges.Single();
            Assert.AreEqual(("FromOSC", 0f, 1f, true), (range.address, range.min, range.max, range.notSynced));

            // Kept when the range or the steps change
            UnrecognizedFields(0)[1].value = 3f;
            AddStep("|x| Absolute");
            Assert.IsTrue(_my.inputRanges.Single().notSynced);
            Assert.IsFalse(Row(HVRVixxyAggregatorEditor.UnrecognizedRow + 0).Q<Toggle>(HVRVixxyAggregatorEditor.Synced).value);
        }

        [Test]
        public void WhatStillSyncsAnInput_IsShown()
        {
            var control = NewControl("Level", false);
            control.networked = false;
            Open();
            _editor.Generate("Level");
            Label Shown() => Find<Label>(HVRVixxyAggregatorEditor.SyncedNote);
            control.networked = true;
            _inspector.WhenChanged();
            Assert.AreEqual("", Shown().text, "it is synced by this one too");
            Find<Toggle>(HVRVixxyAggregatorEditor.Synced).value = false;
            StringAssert.Contains(control.name, Shown().text);

            control.networked = false;
            _inspector.WhenChanged();
            Assert.AreEqual("", Shown().text);
            NewAggregator("Other", "Result", "Level");
            _inspector.WhenChanged();
            StringAssert.Contains("Other: Result", Shown().text);
        }

        // ---------- warnings ----------

        [Test]
        public void AValidAggregator_HasNoWarning()
        {
            Open();
            _editor.Generate("remapClamped(|JawOpen - JawX|, 0, 1, 0, 100)");
            Assert.IsEmpty(Issues());
        }

        [Test]
        public void ANewComponent_AsksForItsAddresses()
        {
            var fresh = NewObject("Fresh").AddComponent<HVRVixxyAggregator>();
            Open(fresh);
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.EmptyAddress, VAggregatorChecks.EmptyOutput }, Issues());
        }

        [Test]
        public void WarningsAboutAStep_AreInItsRow()
        {
            _my.steps = new[] { HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Add), HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Remap), HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Multiply) };
            _my.steps[0].address.path = "FT/v2/JawOpen";
            _my.steps[1].fromMin = 1f;
            _my.steps[2].operand = HVRVixxyAggregatorOperandKind.Line;
            _my.steps[2].line = 2;
            Open();
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.FirstIsNotStart }, Issues(Row(0)));
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.EmptyFromRange }, Issues(Row(1)));
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.NeedsEarlierLine }, Issues(Row(2)));
            Assert.AreEqual(3, Issues().Count);
        }

        [Test]
        public void NoSteps_IsAWarning()
        {
            _my.steps = Array.Empty<HVRVixxyAggregatorStep>();
            Open();
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.NoSteps }, Issues());
            Assert.IsNotNull(Find<Button>(HVRVixxyAggregatorEditor.AddStepButton));
        }

        [Test]
        public void ALoop_IsShownOnTheInputWhichMakesIt()
        {
            NewAggregator("Second", "Second", "Mine + 1");
            NewAggregator("Third", "Third", "Second * 2");
            _my.output.path = "Mine";
            Open();
            _editor.Generate("JawOpen + Third");
            Assert.IsEmpty(Issues(Row(0)));
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.Loop }, Issues(Row(1)));
        }

        [Test]
        public void UsingItsOwnOutput_IsALoop()
        {
            Open();
            _editor.Generate("Mine + 1");
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.Loop }, Issues());
        }

        [Test]
        public void ProblemsWithTheOutput_AreShown()
        {
            _my.steps[0].address.path = "FT/v2/JawOpen";
            NewControl("Shared", true);
            NewAggregator("Twin", "Shared", "JawOpen");
            _my.output.path = "Shared";
            Open();
            Assert.AreEqual(2, Issues().Count);
            Assert.IsTrue(Issues().Any(issue => issue.Contains("Twin")));
            Assert.IsTrue(Issues().Any(issue => issue.Contains("menu item")));
        }

        [TestCase("FT/v2/JawX")]
        [TestCase("@System/User/VoiceGain")]
        [TestCase("Measured")]
        public void AnOutputWhichAlreadyHasAValue_IsAWarning(string output)
        {
            NewMeasure("Measured");
            _my.steps[0].address.path = "FT/v2/JawOpen";
            _my.output.path = output;
            Open();
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.AlreadyGiven }, Issues());
        }

        // ---------- typing in the fields ----------

        [Test]
        public void TypingTheOutput_KeepsTheField_AndRefreshesTheRest()
        {
            var control = NewControl("New", false);
            NewAggregator("Twin", "New!", "JawOpen");
            _my.output.path = "";
            Open();
            _editor.Generate("JawOpen + Ne");
            var field = OutputField();
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.EmptyOutput }, Issues());
            Assert.IsNull(Find<VisualElement>(HVRVixxyAggregatorEditor.UsedBy));

            void TypeCharacter(char character)
            {
                field.value += character;
                _inspector.serializedObject.ApplyModifiedProperties();
                Assert.AreEqual(field.value, _my.output.path);
                _inspector.WhenChanged();
                Assert.AreSame(field, OutputField(), "a new field would not have the focus");
            }

            TypeCharacter('N');
            Assert.IsEmpty(Issues());
            Assert.IsNull(Find<VisualElement>(HVRVixxyAggregatorEditor.UsedBy));
            TypeCharacter('e');
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.Loop }, Issues(Row(1)));
            TypeCharacter('w');
            Assert.IsEmpty(Issues());
            CollectionAssert.AreEqual(new[] { control.name }, Find<VisualElement>(HVRVixxyAggregatorEditor.UsedBy).Query<Button>().ToList().Select(button => button.text));
            TypeCharacter('!');
            Assert.AreEqual(1, Issues().Count(issue => issue.Contains("Twin")));
        }

        [Test]
        public void TypingInTheOtherFields_KeepsThem()
        {
            Open();
            _editor.Generate("curve(remap(JawOpen, 0, 1, 0, 1) * 2)");
            var fields = _root.Query<FloatField>().ToList();
            void Changed(Action change)
            {
                change();
                _inspector.WhenChanged();
                CollectionAssert.AreEqual(fields, _root.Query<FloatField>().ToList());
            }

            // Both ends are the same while typing 10
            Changed(() => _my.steps[1].fromMin = 1f);
            Assert.AreEqual(1, Issues(Row(1)).Count);
            Changed(() => _my.steps[1].fromMin = 10f);
            Assert.IsEmpty(Issues());
            Changed(() => _my.steps[2].number = 25f);
            Changed(() => _my.steps[3].curve = new AnimationCurve());
            CollectionAssert.AreEqual(new[] { VAggregatorChecks.EmptyCurve }, Issues());
        }

        private TextField AddressField(int step) => _root.Query<TextField>().Where(field => field.bindingPath == $"variables.Array.data[0].steps.Array.data[{step}].address.path").First();

        /// One character at a time: the field has to stay, otherwise it loses the focus.
        private void TypeAddress(int step, string address)
        {
            var field = AddressField(step);
            for (var length = 1; length <= address.Length; length++)
            {
                field.value = address.Substring(0, length);
                _inspector.serializedObject.ApplyModifiedProperties();
                _inspector.WhenChanged();
                Assert.AreEqual(field.value, _my.steps[step].address.path);
                Assert.AreSame(field, AddressField(step), "a new field would not have the focus");
            }
        }

        [Test]
        public void TypingAnAddress_RefreshesTheInputs_AndTheirRange()
        {
            OpenWithFields();
            TypeAddress(0, "FT/v2/Jaw");
            Assert.IsNotNull(Find<VisualElement>(HVRVixxyAggregatorEditor.UnrecognizedRow + 0) ?? Find<VisualElement>(HVRVixxyAggregatorEditor.InputRow + 0));
            TypeAddress(0, "FT/v2/JawX");
            Assert.IsNull(Find<VisualElement>(HVRVixxyAggregatorEditor.UnrecognizedRow + 0));
            Assert.AreEqual("Result: -1 to 1", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
            Assert.AreEqual(-1f, HVRVixxyAggregatorInputRange.Find(_my.inputRanges, "FT/v2/JawX").min, "the others need to know it too");
            Assert.AreEqual(-1f, Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0).lowValue);

            TypeAddress(0, "FromOSC");
            StringAssert.Contains("FromOSC", TextOf(Row(HVRVixxyAggregatorEditor.UnrecognizedRow + 0)));
        }

        private TextField OutputField() => _root.Query<TextField>().Where(field => field.bindingPath == "variables.Array.data[0].output.path").First();

        // ---------- users of the output ----------

        [Test]
        public void TheUsersOfTheOutput_AreListed_AndCanBeSelected()
        {
            var control = NewControl("Mine", false);
            var other = NewAggregator("Other", "Other", "\"Mine\" * 2");
            Open();
            var buttons = Find<VisualElement>(HVRVixxyAggregatorEditor.UsedBy).Query<Button>().ToList();
            CollectionAssert.AreEqual(new[] { control.name, "Other: Other" }, buttons.Select(button => button.text));
            Click(buttons[0]);
            Assert.AreEqual(control.gameObject, Selection.activeObject);
        }

        private static bool OffersToCreateAnAggregator(HVRVixxyControl control) => VAddressSelection.BuildFor(control).childList.Any(item => item.name == VAddressSelection.MakeAggregator);

        [Test]
        public void AControl_CanCreateItsAggregator_OnTheSameObject()
        {
            var control = NewControl("", false);
            control.name = "Smile";
            var editor = (HVRVixxyControlEditor)UnityEditor.Editor.CreateEditor(control);
            try
            {
                editor.CreateInspectorGUI();
                Assert.IsTrue(OffersToCreateAnAggregator(control), "the aggregators of other objects do not count");
                new VLayoutSettings(editor).CreateAggregator();

                var aggregator = control.GetComponent<HVRVixxyAggregator>();
                Assert.AreEqual(1, aggregator.variables.Length);
                Assert.AreEqual(("Smile", "Smile"), (aggregator.variables[0].output.path, control.address.path));
                Assert.AreEqual(aggregator, VAggregatorChecks.ComputedBy(control));
                Assert.IsFalse(OffersToCreateAnAggregator(control));

                new VLayoutSettings(editor).CreateAggregator();
                Assert.AreEqual(1, control.GetComponents<HVRVixxyAggregator>().Length);

                Undo.PerformUndo();
                Assert.IsNull(control.GetComponent<HVRVixxyAggregator>(), "all of it is a single Undo step");
                Assert.AreEqual("", control.address.path);
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }
        }

        [TestCase("Free", "Free")]
        [TestCase("mine", "mine 2")] // The output of an aggregator of this avatar
        [TestCase("JawOpen", "JawOpen 2")] // Face tracking
        [TestCase("Used", "Used 3")]
        [TestCase("Left/\"Right\"", "Left__Right_")]
        [TestCase("  ", "Value")]
        public void TheAddressOfACreatedAggregator_IsNotUsedByAnythingElse(string objectName, string expected)
        {
            NewControl("Used", false);
            NewControl("Used 2", false);
            Assert.AreEqual(expected, VAggregatorAddresses.Of(_component).NewAddressFor(objectName));
        }

        [Test]
        public void TheInspectorOfTheControl_SaysWhichAggregatorComputesIt()
        {
            var computed = NewControl("Mine", false);
            var other = NewControl("Other", false);
            Assert.AreEqual(_component, VAggregatorChecks.ComputedBy(computed));
            Assert.IsNull(VAggregatorChecks.ComputedBy(other));

            var editor = UnityEditor.Editor.CreateEditor(computed);
            try
            {
                var root = editor.CreateInspectorGUI();
                StringAssert.Contains(_component.name, root.Q<Button>(VLayoutSettings.ComputedByName).text);
                StringAssert.Contains("everyone computes it", TextOf(root));
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void ThePicker_ListsAggregators_ButNotItself()
        {
            NewAggregator("Other", "Results/Total", "JawOpen");
            NewMeasure("Measured");
            NewControl("Body/Weight", true);
            var root = VAddressSelection.BuildInputs(VAggregatorAddresses.Of(_component).For(_my));
            var all = new List<string>();
            void Collect(UnityEditor.IMGUI.Controls.AdvancedDropdownItem item)
            {
                all.Add(item.name);
                foreach (var child in item.childList) Collect(child);
            }
            Collect(root);
            foreach (var expected in new[] { "Results/Total", "Measured", "Body/Weight", "FT/v2/JawOpen", "@System/User/VoiceGain" }) CollectionAssert.Contains(all, expected);
            CollectionAssert.DoesNotContain(all, "Mine");
            CollectionAssert.DoesNotContain(all, VAddressSelection.MakeMenu);
            CollectionAssert.DoesNotContain(all, VAddressSelection.MakeAggregator);
        }

        [Test]
        public void TheListOfSteps_HasEveryOperationOnce()
        {
            var categories = VOperationSelection.Build().childList;
            CollectionAssert.AreEquivalent(Enum.GetNames(typeof(HVRVixxyAggregatorOperation)), categories.SelectMany(category => category.childList).Select(item => item.name));
        }

        [Test]
        public void Operations_AreInTwoCategories()
        {
            var categories = VOperationSelection.Build().childList;
            CollectionAssert.AreEqual(new[] { "Math operators", "Boolean algebra" }, categories.Select(category => category.name));
            CollectionAssert.AreEqual(new[] { "GreaterThan", "LessThan", "GreaterOrEqual", "LessOrEqual", "And", "Or", "Not", "Xor" }, categories[1].childList.Select(item => item.name));
            Assert.AreEqual("Boolean algebra/Xor", VAggregatorVariableEditor.MenuPathOf("Xor"));
            Assert.AreEqual("Math operators/Ceil", VAggregatorVariableEditor.MenuPathOf("Ceil"));
        }

        // ---------- several values ----------

        private ListView VariableList => _root.Q<ListView>();
        private List<string> Labels => Enumerable.Range(0, _component.variables.Length).Select(index =>
        {
            var label = new Label();
            VariableList.bindItem(label, index);
            return label.text;
        }).ToList();
        private string Title => Find<Label>(HVRVixxyAggregatorEditor.Title).text;
        private VAggregatorVariableEditor Second => _inspector.Sections[1];

        /// The second one is selected
        private void OpenWithTwo()
        {
            Open();
            _editor.Generate("JawOpen * 2");
            _inspector.AddVariable();
            _component.variables[1].output.path = "Second";
            _inspector.WhenChanged();
            Second.Generate("Mine + 1");
        }

        [Test]
        public void OnlyTheSelectedVariable_IsShown()
        {
            OpenWithTwo();
            CollectionAssert.AreEqual(new[] { "Mine = JawOpen * 2", "Second = Mine + 1" }, Labels);
            Assert.AreEqual(1, VariableList.selectedIndex, "a new one is selected");
            Assert.AreEqual("Value #2 (Second)", Title);
            Assert.AreEqual(1, _root.Query<TextField>(HVRVixxyAggregatorEditor.FormulaField).ToList().Count);
            Click(HVRVixxyAggregatorEditor.EditButton);
            Find<TextField>(HVRVixxyAggregatorEditor.FormulaField).value = "Mine + 5";
            Assert.AreEqual(("JawOpen * 2", "Mine + 5"), (_component.variables[0].formula, _component.variables[1].formula));

            VariableList.selectedIndex = 0;
            Assert.AreEqual("Value #1 (Mine)", Title);
            Assert.AreEqual("JawOpen * 2", Find<TextField>(HVRVixxyAggregatorEditor.FormulaField).value);
            Assert.AreEqual(1, _root.Query<TextField>(HVRVixxyAggregatorEditor.FormulaField).ToList().Count);
            Assert.AreEqual(("JawOpen * 2", "Mine + 5"), (_component.variables[0].formula, _component.variables[1].formula));
        }

        [Test]
        public void AVariable_CanUseAnotherOneOfTheSameComponent()
        {
            OpenWithTwo();
            Assert.AreEqual("Result: 1 to 3", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);
            // What it uses is changed
            _component.variables[0].steps[1].number = 10f;
            _inspector.WhenChanged();
            Assert.AreEqual("Result: 1 to 11", Find<Label>(HVRVixxyAggregatorEditor.RangeLabel).text);

            // The user of the first one is the second one, which can be selected
            _inspector.Select(0);
            var user = Find<VisualElement>(HVRVixxyAggregatorEditor.UsedBy).Query<Button>().ToList().Single();
            Assert.AreEqual("My aggregator: Second", user.text);
            Click(user);
            Assert.AreEqual("Value #2 (Second)", Title);
            Assert.AreEqual(1, VariableList.selectedIndex);
        }

        [Test]
        public void TheList_MarksTheVariablesWithAWarning()
        {
            OpenWithTwo();
            _inspector.Select(0);
            _editor.Generate("Second");
            CollectionAssert.AreEqual(new[] { "\u26A0 Mine = Second", "\u26A0 Second = Mine + 1" }, Labels, "a loop");
            CollectionAssert.Contains(Issues(), VAggregatorChecks.Loop);
            _editor.Generate("JawOpen");
            CollectionAssert.AreEqual(new[] { "Mine = JawOpen", "Second = Mine + 1" }, Labels);

            _inspector.Select(1);
            Second.Generate("JawOpen");
            _component.variables[1].output.path = "Mine";
            _inspector.WhenChanged();
            Assert.IsTrue(Labels.All(label => label.StartsWith("\u26A0")));
            Assert.AreEqual(1, Issues().Count(issue => issue.Contains("has the same output")));
        }

        [Test]
        public void MovingAndRemovingVariables_KeepsWhatIsInThem()
        {
            OpenWithTwo();
            Find<Slider>(HVRVixxyAggregatorEditor.InputTest + 0).value = 0.5f;
            Undo.IncrementCurrentGroup();
            VariableList.viewController.Move(1, 0); // What dragging does
            Assert.AreEqual("Value #1 (Second)", Title);
            CollectionAssert.AreEqual(new[] { "Second = Mine + 1", "Mine = JawOpen * 2" }, Labels);
            Assert.AreEqual("1.5", Find<Label>(HVRVixxyAggregatorEditor.TestResult).text, "the test moves with it");
            _inspector.WhenChanged();
            _inspector.Rebuild();
            CollectionAssert.AreEqual(new[] { "Second = Mine + 1", "Mine = JawOpen * 2" }, Labels);

            Undo.IncrementCurrentGroup();
            _inspector.RemoveVariable(0);
            Assert.AreEqual("Value #1 (Mine)", Title);
            Assert.AreEqual("JawOpen * 2", _component.variables.Single().formula);

            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            _inspector.Rebuild();
            CollectionAssert.AreEqual(new[] { "Second = Mine + 1", "Mine = JawOpen * 2" }, Labels);
        }

        [Test]
        public void EveryVariable_CanBeRemoved_AndAddedAgain()
        {
            Open();
            _inspector.RemoveVariable(0);
            Assert.IsEmpty(_component.variables);
            Assert.IsNull(Find<Label>(HVRVixxyAggregatorEditor.Title));
            _inspector.WhenChanged();
            _inspector.AddVariable();
            Assert.AreEqual(1, _my.steps.Length);
            Assert.AreEqual("Value #1 (no output)", Title);
        }

        [Test]
        public void ChangesOfTheOtherVariables_KeepTheFields_AndRefreshTheList()
        {
            OpenWithTwo();
            var field = Find<TextField>(HVRVixxyAggregatorEditor.FormulaField);
            _my.steps[1].number = 7f;
            _my.output.path = "Renamed";
            _inspector.WhenChanged();
            Assert.AreSame(field, Find<TextField>(HVRVixxyAggregatorEditor.FormulaField));
            StringAssert.StartsWith("Renamed", Labels[0]);
            Assert.AreEqual("Mine + 1", _component.variables[1].formula);
        }

        // ---------- the component ----------

        [Test]
        public void Everything_IsKeptInAPrefab()
        {
            const string path = "Assets/VixxyAggregatorTest.prefab";
            Open();
            _editor.Generate("curve(remapClamped(|JawX - 0.5|, 0, 1, 0, 100))");
            _my.steps.Last().curve.AddKey(50f, 80f);
            try
            {
                PrefabUtility.SaveAsPrefabAsset(_component.gameObject, path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var saved = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<HVRVixxyAggregator>().variables[0];
                Assert.IsTrue(VAggregatorSteps.AreSame(_my.steps, saved.steps));
                Assert.AreEqual(80f, saved.steps.Last().curve.Evaluate(50f), 1e-3f);
                Assert.AreEqual(_my.formula, saved.formula);
                Assert.IsTrue(saved.formulaFrozen);
                Assert.AreEqual(_my.output.path, saved.output.path);
                Assert.AreEqual(-1f, saved.inputRanges.Single().min);
            }
            finally
            {
                AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void ChangingAnInstanceOfAPrefab_IsAnOverride()
        {
            const string path = "Assets/VixxyAggregatorTest.prefab";
            try
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(_component.gameObject, path);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _avatar.transform);
                Open(instance.GetComponent<HVRVixxyAggregator>());
                _editor.Generate("JawOpen - JawX");
                var changes = PrefabUtility.GetPropertyModifications(instance).Select(change => change.propertyPath).ToList();
                CollectionAssert.Contains(changes, "variables.Array.data[0].formula");
                CollectionAssert.Contains(changes, "variables.Array.data[0].steps.Array.size");
            }
            finally
            {
                Close();
                AssetDatabase.DeleteAsset(path);
            }
        }

        // ---------- helpers ----------

        private void Open(HVRVixxyAggregator target = null)
        {
            Close();
            _inspector = (HVRVixxyAggregatorEditor)UnityEditor.Editor.CreateEditor(target != null ? target : _component);
            _root = _inspector.CreateInspectorGUI();
            // Fields only send their events once they are in a window. Without a desktop (batch mode), Unity asserts while showing it.
            LogAssert.ignoreFailingMessages = true;
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.ShowUtility();
            _window.rootVisualElement.Add(_root);
        }

        /// The fields of the properties only get their content in a window: right away when built there, otherwise a moment later.
        private void OpenWithFields()
        {
            Open();
            _inspector.Rebuild();
        }

        private void Close()
        {
            if (_window != null) _window.Close();
            _window = null;
            if (_inspector != null) Object.DestroyImmediate(_inspector);
            _inspector = null;
        }

        private void AddStep(string label) => _editor.AddStep(VAggregatorVariableEditor.Operations[VAggregatorVariableEditor.OperationLabels.IndexOf(label)]);
        private T Find<T>(string name) where T : VisualElement => _root.Q<T>(name);
        private VisualElement Row(int step) => Find<VisualElement>(HVRVixxyAggregatorEditor.StepRow + step);
        private VisualElement Row(string name) => Find<VisualElement>(name);
        private Button ButtonNamed(string text) => _root.Query<Button>().Where(button => button.text == text).First();
        private void Type(string text) => Find<TextField>(HVRVixxyAggregatorEditor.FormulaField).value = text;
        private void Click(string name) => Click(Find<Button>(name));

        private static void Click(Button button)
        {
            Assert.IsNotNull(button, "the button was not found");
            Assert.IsTrue(button.enabledInHierarchy, "the button is disabled");
            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
        }

        private string StatusText() => TextOf(Find<VisualElement>(HVRVixxyAggregatorEditor.FormulaStatus));

        private static string TextOf(VisualElement element)
        {
            var texts = element.Query<TextElement>().ToList().Select(text => text.text);
            var help = element.Query<HelpBox>().ToList().Select(box => box.text);
            return string.Join("\n", texts.Concat(help));
        }

        private List<string> Issues() => Issues(_root);
        private static List<string> Issues(VisualElement element) => element.Query<HelpBox>(HVRVixxyAggregatorEditor.Issue).ToList().Select(box => box.text).ToList();

        private static VResolvedName Resolve(VAggregatorAddresses addresses, string name) => addresses.Resolve(new VAggregatorFormula.Name(name, false));

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_avatar.transform);
            return go;
        }

        private HVRVixxyAggregator NewAggregator(string name, string output, string formula)
        {
            var aggregator = NewObject(name).AddComponent<HVRVixxyAggregator>();
            var variable = aggregator.variables[0];
            variable.output.path = output;
            if (formula != "") variable.steps = StepsOf(aggregator, formula);
            return aggregator;
        }

        private static HVRVixxyAggregatorStep[] StepsOf(HVRVixxyAggregator aggregator, string formula)
        {
            return VAggregatorFormula.Parse(formula).Generate(typed => Resolve(VAggregatorAddresses.Of(aggregator), typed.text).address);
        }

        private HVRVixxyControl NewControl(string address, bool withMenu, float low = 0f, float high = 1f)
        {
            var control = NewObject($"Control of {address}").AddComponent<HVRVixxyControl>();
            control.address.path = address;
            control.choices = new[] { new HVRVixxyChoiceControl { value = low }, new HVRVixxyChoiceControl { value = high } };
            if (withMenu) control.gameObject.AddComponent<HVRVixxyMenuItem>();
            return control;
        }

        private HVRMeasure NewMeasure(string address)
        {
            var measure = NewObject("Measure").AddComponent<HVRMeasure>();
            measure.valueAddress = new HVRAddressSelectorToggle { isActive = true, address = new HVRAddressSelector { path = address } };
            return measure;
        }
    }
}
