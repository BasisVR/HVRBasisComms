using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Basis.Network.Core;
using Basis.Scripts.BasisSdk;
using HVR.Vixxy;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// Aggregators compute an address from other addresses, on an avatar which has its own variables.
    public class VixxyAggregatorTests
    {
        private readonly List<GameObject> _toDestroy = new();
        private int _uniqueNumber;
        private GameObject _avatar;
        private HVRVariableStore _store;

        [SetUp]
        public void SetUp()
        {
            _store = new HVRVariableStore();
            _avatar = NewAvatar(_store);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _toDestroy) if (go != null) Object.DestroyImmediate(go);
            _toDestroy.Clear();
            foreach (var orchestrator in Object.FindObjectsByType<HVRVixxyOrchestrator>(FindObjectsInactive.Include)) Object.DestroyImmediate(orchestrator.gameObject);
        }

        // ---------- the calculation ----------

        [Test]
        public void Subtracting_GoesFromMinusOneToOne()
        {
            var steps = new[] { Start("A"), Subtract("B") };
            Assert.AreEqual(1f, Calculate(steps, 1f, 0f));
            Assert.AreEqual(-1f, Calculate(steps, 0f, 1f));
            Assert.AreEqual(0f, Calculate(steps, 1f, 1f));
            Assert.AreEqual(0.25f, Calculate(steps, 0.75f, 0.5f));
        }

        [TestCase(2f, 3f, 5f)]
        [TestCase(-2f, 0.5f, -1.5f)]
        public void Add(float a, float b, float expected) => Assert.AreEqual(expected, Calculate(new[] { Start("A"), Add("B") }, a, b));

        [TestCase(2f, 3f, 6f)]
        [TestCase(-2f, 0.5f, -1f)]
        [TestCase(5f, 0f, 0f)]
        public void Multiply(float a, float b, float expected) => Assert.AreEqual(expected, Calculate(new[] { Start("A"), Multiply("B") }, a, b));

        [TestCase(3f, 2f, 0f, 1.5f)]
        [TestCase(-3f, 2f, 9f, -1.5f)]
        [TestCase(0f, 2f, 9f, 0f)]
        [TestCase(3f, 0f, 0f, 0f)]
        [TestCase(3f, 0f, 9f, 9f)]
        [TestCase(0f, 0f, 9f, 9f)]
        [TestCase(-3f, -0f, 9f, 9f)]
        [TestCase(3f, 1e-45f, 9f, 9f, TestName = "Divide_ByTheSmallestNumber")]
        [TestCase(float.MaxValue, 0.1f, 9f, 9f, TestName = "Divide_ResultTooLarge")]
        public void Divide(float a, float b, float whenUndefined, float expected)
        {
            var divide = Of(HVRVixxyAggregatorOperation.Divide, "B");
            divide.whenUndefined = whenUndefined;
            Assert.AreEqual(expected, Calculate(new[] { Start("A"), divide }, a, b));
        }

        [Test]
        public void DividingByZero_StillGivesTheResultToAControl()
        {
            NewUnusedAggregator("Out", Start("A"), Of(HVRVixxyAggregatorOperation.Divide, "B"));
            var control = NewControl("Out", 0f, 1f);
            Ready();
            Submit("A", 0.25f);
            Submit("B", 0.5f);
            Tick();
            Assert.AreEqual(0.5f, control.ActuatedValue, 1e-5f);
            Submit("B", 0f);
            Tick();
            Assert.AreEqual(0f, control.ActuatedValue, 1e-5f);
        }

        [TestCase(1.2f, 2f, 1f, 1f)]
        [TestCase(1.5f, 2f, 1f, 2f)]
        [TestCase(2.5f, 3f, 2f, 3f)]
        [TestCase(-1.2f, -1f, -2f, -1f)]
        [TestCase(-0.5f, 0f, -1f, -1f)]
        [TestCase(3f, 3f, 3f, 3f)]
        public void CeilFloorAndRound(float value, float ceil, float floor, float round)
        {
            float Of(HVRVixxyAggregatorOperation operation) => Calculate(new[] { Start("A"), HVRVixxyAggregatorStep.New(operation) }, value);
            Assert.AreEqual((ceil, floor, round), (Of(HVRVixxyAggregatorOperation.Ceil), Of(HVRVixxyAggregatorOperation.Floor), Of(HVRVixxyAggregatorOperation.Round)));
        }

        [TestCase(0.25f, 1f, 0.25f)]
        [TestCase(1.25f, 1f, 0.25f)]
        [TestCase(-0.25f, 1f, 0.75f)]
        [TestCase(-7f, 3f, 2f)]
        [TestCase(1f, 1f, 0f)]
        [TestCase(0f, 1f, 0f)]
        [TestCase(1.25f, 0.5f, 0.25f)]
        [TestCase(1.25f, -1f, 0.25f)]
        [TestCase(5f, 0f, 0f)]
        [TestCase(float.PositiveInfinity, 1f, 0f)]
        public void Repeat(float value, float length, float expected)
        {
            Assert.AreEqual(expected, Calculate(new[] { Start("A"), Of(HVRVixxyAggregatorOperation.Repeat, "B") }, value, length), 1e-5f);
        }

        // Results for (A, B): (0, 0), (0, 1), (1, 0), (1, 1)
        [TestCase(nameof(HVRVixxyAggregatorOperation.GreaterThan), 0f, 0f, 1f, 0f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.LessThan), 0f, 1f, 0f, 0f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.GreaterOrEqual), 1f, 0f, 1f, 1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.LessOrEqual), 1f, 1f, 0f, 1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.And), 0f, 0f, 0f, 1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Or), 0f, 1f, 1f, 1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Xor), 0f, 1f, 1f, 0f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Not), 1f, 1f, 0f, 0f)]
        public void Booleans(string operation, float neither, float onlyB, float onlyA, float both)
        {
            var steps = new[] { Start("A"), Of(System.Enum.Parse<HVRVixxyAggregatorOperation>(operation), "B") };
            Assert.AreEqual((neither, onlyB, onlyA, both), (Calculate(steps, 0f, 0f), Calculate(steps, 0f, 1f), Calculate(steps, 1f, 0f), Calculate(steps, 1f, 1f)));
        }

        [Test]
        public void SkippedSteps_GiveTheRightResultToAControl_AndTheInspectorSeesThemAll()
        {
            // A * (B + 1)
            var product = Of(HVRVixxyAggregatorOperation.Multiply, 0f);
            product.operand = HVRVixxyAggregatorOperandKind.Line;
            var aggregator = NewUnusedAggregator("Out", Start("A"), Start("B"), Of(HVRVixxyAggregatorOperation.Add, 1f), product);
            var control = NewControl("Out", 0f, 1f);
            Ready();
            Submit("A", 0.5f);
            Submit("B", 0.5f);
            Tick();
            Assert.AreEqual(0.75f, control.ActuatedValue, 1e-5f);
            Submit("A", 0f);
            Submit("B", 1f);
            Tick();
            Assert.AreEqual(0f, control.ActuatedValue, 1e-5f);
            CollectionAssert.AreEqual(new[] { 0f, 1f, 2f, 0f }, aggregator.Calculation.EveryLine());
            Submit("A", 0.25f);
            Tick();
            Assert.AreEqual(0.5f, control.ActuatedValue, 1e-5f, "what changed while it was skipped is used");
        }

        [TestCase(-0.25f, 0f)]
        [TestCase(0.001f, 0f)]
        [TestCase(-0f, 1f)]
        [TestCase(float.NaN, 1f)]
        public void Not_OfAnythingOtherThanZero_IsFalse(float value, float expected)
        {
            Assert.AreEqual(expected, Calculate(new[] { Start("A"), HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Not) }, value));
        }

        [Test]
        public void ABoolean_ActivatesAControl()
        {
            NewUnusedAggregator("Out", Start("A"), Of(HVRVixxyAggregatorOperation.GreaterThan, 0.5f), Of(HVRVixxyAggregatorOperation.And, "B"));
            var control = NewControl("Out", 0f, 1f);
            Ready();
            Submit("A", 0.75f);
            Tick();
            Assert.AreEqual(0f, control.ActuatedValue);
            Submit("B", 1f);
            Tick();
            Assert.AreEqual(1f, control.ActuatedValue);
            Submit("A", 0.5f);
            Tick();
            Assert.AreEqual(0f, control.ActuatedValue);
        }

        [TestCase(nameof(HVRVixxyAggregatorOperation.Cos), 0f, 1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Cos), Mathf.PI, -1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Sin), Mathf.PI / 2f, 1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Sin), -Mathf.PI / 2f, -1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Tan), Mathf.PI / 4f, 1f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Acos), 1f, 0f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Acos), -1f, Mathf.PI)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Asin), 1f, Mathf.PI / 2f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Atan), 1f, Mathf.PI / 4f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Atan), -1000000f, -Mathf.PI / 2f)]
        // No result
        [TestCase(nameof(HVRVixxyAggregatorOperation.Acos), 1.1f, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Acos), -1.1f, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Asin), 2f, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Asin), float.NaN, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Atan), float.NaN, 0f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Tan), Mathf.PI / 2f, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Tan), -Mathf.PI / 2f, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Tan), 1.5708f, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Tan), float.NaN, 9f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Tan), Mathf.PI, 0f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Sin), float.PositiveInfinity, 0f)]
        // Not exactly 1, because of the calculations before
        [TestCase(nameof(HVRVixxyAggregatorOperation.Asin), 1.0000001f, Mathf.PI / 2f)]
        [TestCase(nameof(HVRVixxyAggregatorOperation.Acos), -1.0000001f, Mathf.PI)]
        public void Trigonometry(string operation, float value, float expected)
        {
            var step = HVRVixxyAggregatorStep.New(System.Enum.Parse<HVRVixxyAggregatorOperation>(operation));
            step.whenUndefined = 9f;
            Assert.AreEqual(expected, Calculate(new[] { Start("A"), step }, value), 1e-5f);
        }

        [TestCase(-0.5f, 0.5f)]
        [TestCase(0.5f, 0.5f)]
        [TestCase(0f, 0f)]
        public void Absolute(float value, float expected) => Assert.AreEqual(expected, Calculate(new[] { Start("A"), Abs() }, value));

        [Test]
        public void Numbers_CanBeUsedInsteadOfVariables()
        {
            Assert.AreEqual(4f, Calculate(new[] { Start(10f), Subtract(4f), Multiply(0.5f), Add(1f) }));
        }

        [Test]
        public void Steps_AreAppliedFromTopToBottom()
        {
            Assert.AreEqual(6f, Calculate(new[] { Start("A"), Add(1f), Multiply(2f) }, 2f));
            Assert.AreEqual(5f, Calculate(new[] { Start("A"), Multiply(2f), Add(1f) }, 2f));
        }

        [TestCase(0f, 0f, 1f, 10f, 20f, true, 10f)]
        [TestCase(0.5f, 0f, 1f, 10f, 20f, true, 15f)]
        [TestCase(1f, 0f, 1f, 10f, 20f, true, 20f)]
        [TestCase(2f, 0f, 1f, 10f, 20f, true, 20f, TestName = "Remap_Clamped_AboveTheRange")]
        [TestCase(-1f, 0f, 1f, 10f, 20f, true, 10f, TestName = "Remap_Clamped_BelowTheRange")]
        [TestCase(2f, 0f, 1f, 10f, 20f, false, 30f, TestName = "Remap_NotClamped_AboveTheRange")]
        [TestCase(-1f, 0f, 1f, 10f, 20f, false, 0f, TestName = "Remap_NotClamped_BelowTheRange")]
        [TestCase(0f, -1f, 1f, 0f, 1f, true, 0.5f, TestName = "Remap_FromBothSidesToOne")]
        [TestCase(0.25f, 0f, 1f, 1f, 0f, true, 0.75f, TestName = "Remap_ToReversed")]
        [TestCase(2f, 0f, 1f, 1f, 0f, true, 0f, TestName = "Remap_ToReversed_Clamped")]
        [TestCase(0.25f, 1f, 0f, 0f, 1f, true, 0.75f, TestName = "Remap_FromReversed")]
        [TestCase(2f, 1f, 0f, 0f, 1f, true, 0f, TestName = "Remap_FromReversed_Clamped")]
        [TestCase(0.5f, 0.5f, 0.5f, 3f, 4f, true, 3f, TestName = "Remap_FromEmpty_Clamped")]
        [TestCase(9f, 0.5f, 0.5f, 3f, 4f, false, 3f, TestName = "Remap_FromEmpty_NotClamped")]
        public void Remap(float value, float fromMin, float fromMax, float toMin, float toMax, bool clamp, float expected)
        {
            Assert.AreEqual(expected, Calculate(new[] { Start("A"), Remap(fromMin, fromMax, toMin, toMax, clamp) }, value), 1e-5f);
        }

        [TestCase(0f, 0f)]
        [TestCase(0.25f, 0.5f)]
        [TestCase(0.5f, 1f)]
        [TestCase(1f, 0f)]
        [TestCase(3f, 0f, TestName = "Curve_AfterItsEnd")]
        [TestCase(-3f, 0f, TestName = "Curve_BeforeItsStart")]
        public void Curve(float value, float expected)
        {
            Assert.AreEqual(expected, Calculate(new[] { Start("A"), CurveUpAndDown() }, value), 1e-4f);
        }

        [Test]
        public void ACurveWithoutPoints_DoesNothing()
        {
            var empty = HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Curve);
            Assert.AreEqual(0.3f, Calculate(new[] { Start("A"), empty }, 0.3f));
            empty.curve = new AnimationCurve();
            Assert.AreEqual(0.3f, Calculate(new[] { Start("A"), empty }, 0.3f));
        }

        [Test]
        public void ACurve_CanBeFollowedByOtherSteps_AndDrivesAControl()
        {
            NewAggregator("Out", Start("A"), CurveUpAndDown(), Multiply(0.5f));
            var control = NewControl("Out", 0f, 1f);
            Ready();
            Submit("A", 0.5f);
            Tick();
            Assert.AreEqual(0.5f, control.ActuatedValue, 1e-4f);
        }

        /// (A - B) * (C + D)
        [Test]
        public void ALine_CanUseTheResultOfAnEarlierLine()
        {
            var steps = new[] { Start("A"), Subtract("B"), Start("C"), Add("D"), OfLine(HVRVixxyAggregatorOperation.Multiply, 1) };
            Assert.AreEqual((5f - 3f) * (4f + 6f), Calculate(steps, 5f, 3f, 4f, 6f));
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(-1)]
        public void ALineWhichIsNotEarlier_CountsAsZero(int line)
        {
            Assert.AreEqual(2f, Calculate(new[] { Start("A"), OfLine(HVRVixxyAggregatorOperation.Add, line) }, 2f));
        }

        [Test]
        public void AnEmptyAddress_CountsAsZero()
        {
            Assert.AreEqual(2f, Calculate(new[] { Start("A"), Add("") }, 2f));
        }

        [Test]
        public void NoSteps_GiveZero()
        {
            Assert.AreEqual(0f, Calculate(Array.Empty<HVRVixxyAggregatorStep>()));
        }

        [Test]
        public void TheSameVariableTwice_IsOneInput()
        {
            var bake = HVRVixxyAggregatorBake.Of(new[] { Start("A"), Multiply("A") });
            CollectionAssert.AreEqual(new[] { Name("A") }, bake.inputs);
            Assert.AreEqual(9f, bake.Evaluate(new[] { 3f }, new float[2]));
        }

        [Test]
        public void AnUnknownOperation_FromANewerVersion_IsIgnored()
        {
            Assert.AreEqual(2f, Calculate(new[] { Start("A"), HVRVixxyAggregatorStep.New((HVRVixxyAggregatorOperation)99) }, 2f));
        }

        // ---------- on an avatar ----------

        [Test]
        public void TheResult_IsComputedWhenAnInputChanges()
        {
            var aggregator = NewAggregator("Out", Start("A"), Subtract("B"));
            Ready();
            Submit("A", 0.75f);
            Submit("B", 0.5f);
            Tick();
            Assert.AreEqual(0.25f, Value("Out"), 1e-5f);
            Submit("B", 1f);
            Tick();
            Assert.AreEqual(-0.25f, Value("Out"), 1e-5f);
            CollectionAssert.AreEqual(new[] { 0.75f, -0.25f }, aggregator.LineResults);
        }

        [Test]
        public void TheFirstResult_UsesTheValuesTheInputsAlreadyHave()
        {
            _store.SubmitOrDefineDefaultValue(Id("A"), 0.5f);
            NewAggregator("Out", Start("A"), Add(0.25f));
            Ready();
            Tick();
            Assert.AreEqual(0.75f, Value("Out"), 1e-5f);
        }

        /// A, then B = A + 1, then C = B * 2, whatever their order in the hierarchy.
        [TestCase(true)]
        [TestCase(false)]
        public void AChain_IsUpToDateInTheSameTick(bool inOrder)
        {
            void First() => NewAggregator("B", Start("A"), Add(1f));
            void Second() => NewAggregator("C", Start("B"), Multiply(2f));
            void Third() => NewAggregator("D", Start("C"), Subtract("B"));
            if (inOrder) { First(); Second(); Third(); }
            else { Third(); Second(); First(); }
            Ready();
            Tick();
            Assert.AreEqual(1f, Value("D"), 1e-5f);

            Submit("A", 1f);
            Tick();
            Assert.AreEqual(2f, Value("B"), 1e-5f);
            Assert.AreEqual(4f, Value("C"), 1e-5f);
            Assert.AreEqual(2f, Value("D"), 1e-5f);
        }

        [Test]
        public void EveryAggregator_IsComputedOnlyOncePerTick()
        {
            // D depends on A through two ways
            NewAggregator("D", Start("B"), Add("C"));
            NewAggregator("B", Start("A"), Add(1f));
            NewAggregator("C", Start("A"), Add(2f));
            Ready();
            Tick();
            var received = Listen("D");
            Submit("A", 1f);
            Tick();
            CollectionAssert.AreEqual(new[] { 5f }, received);
        }

        [Test]
        public void TheResult_IsOnlyPassedOnWhenItChanges()
        {
            NewAggregator("Out", Start("A"), Abs()).Variable.inputRanges = new[] { new HVRVixxyAggregatorInputRange { address = Name("A"), min = -1f, max = 1f } };
            Ready();
            Submit("A", 0.5f);
            Tick();
            var received = Listen("Out");
            Submit("A", 0.5f);
            Tick();
            Submit("A", -0.5f);
            Tick();
            Assert.IsEmpty(received);
            Submit("A", 1f);
            Tick();
            CollectionAssert.AreEqual(new[] { 1f }, received);
        }

        [Test]
        public void AControl_FollowsTheResult_InTheSameTick()
        {
            NewAggregator("Out", Start("A"), Multiply(0.5f));
            var control = NewControl("Out", 0f, 1f);
            Ready();
            Tick();
            Submit("A", 1f);
            Tick();
            Assert.AreEqual(0.5f, control.ActuatedValue, 1e-5f);
            Submit("A", 0.5f);
            Tick();
            Assert.AreEqual(0.25f, control.ActuatedValue, 1e-5f);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheDefaultValueOfAControl_DoesNotReplaceTheResult(bool controlFirst)
        {
            _store.SubmitOrDefineDefaultValue(Id("A"), 0.25f);
            if (!controlFirst) NewAggregator("Out", Start("A"));
            var control = NewControl("Out", 0f, 1f);
            control.defaultValue = 1f;
            if (controlFirst) NewAggregator("Out", Start("A"));
            Ready();
            Tick();
            Assert.AreEqual(0.25f, Value("Out"), 1e-5f);
            Assert.AreEqual(0.25f, control.ActuatedValue, 1e-5f);
        }

        [Test]
        public void AControlWhichArrivesLater_GetsTheResult()
        {
            _store.SubmitOrDefineDefaultValue(Id("A"), 0.25f);
            NewAggregator("Out", Start("A"));
            Ready();
            Tick();
            Tick();
            var control = NewControl("Out", 0f, 1f);
            control.OnHVRAvatarReady(true);
            Tick();
            Assert.AreEqual(0.25f, control.ActuatedValue, 1e-5f);
        }

        [Test]
        public void WhenSomethingElseWritesToTheOutput_TheResultIsPutBack()
        {
            NewAggregator("Out", Start("A"));
            var control = NewControl("Out", 0f, 1f);
            Ready();
            Submit("A", 0.5f);
            Tick();
            Submit("Out", 1f);
            Tick();
            Assert.AreEqual(0.5f, Value("Out"), 1e-5f);
            Assert.AreEqual(0.5f, control.ActuatedValue, 1e-5f);
        }

        [Test]
        public void VeryLargeInputs_DoNotGiveAnInvalidResult()
        {
            NewAggregator("Out", Start("A"), Multiply("A"), Subtract("A"));
            Ready();
            foreach (var range in Orchestrator()._toBeNetworked) range.max = float.MaxValue;
            Submit("A", float.PositiveInfinity);
            Submit("A", float.NaN);
            Tick();
            Assert.IsFalse(float.IsNaN(Value("Out")) || float.IsInfinity(Value("Out")));
        }

        [Test]
        public void AnOverflow_KeepsThePreviousResult()
        {
            // A measure is not limited to a range
            NewMeasure("A");
            NewAggregator("Out", Start("A"), Multiply("A"));
            Ready();
            Submit("A", 2f);
            Tick();
            Submit("A", float.MaxValue);
            Tick();
            Assert.AreEqual(4f, Value("Out"));
            Submit("A", 3f);
            Tick();
            Assert.AreEqual(9f, Value("Out"));
        }

        [Test]
        public void WithoutOutput_NothingHappens()
        {
            var aggregator = NewAggregator("", Start("A"));
            Ready();
            Submit("A", 1f);
            Tick();
            Assert.IsTrue(aggregator.IsInitialized);
            Assert.IsEmpty(Orchestrator()._toBeNetworked);
        }

        // ---------- loops and conflicts ----------

        [Test]
        public void ALoop_IsRefused_AndLoggedOnce()
        {
            var a = NewAggregator("A", Start("B"), Add(1f));
            var b = NewAggregator("B", Start("A"), Add(1f));
            var after = NewAggregator("After", Start("A"));
            var other = NewAggregator("Other", Start("C"), Add(1f));
            LogAssert.Expect(LogType.Error, new Regex("values are ignored.*\"A.*\"B.*\"After"));
            Ready();
            for (var i = 0; i < 5; i++) Tick();
            Submit("C", 1f);
            Tick();
            Assert.IsTrue(a.IsRefused && b.IsRefused && after.IsRefused);
            Assert.IsFalse(other.IsRefused);
            Assert.AreEqual(0f, Value("A"));
            Assert.AreEqual(2f, Value("Other"));
        }

        [Test]
        public void AnAggregatorUsingItsOwnOutput_IsRefused()
        {
            var aggregator = NewAggregator("A", Start("A"), Add(1f));
            LogAssert.Expect(LogType.Error, new Regex("values are ignored"));
            Ready();
            for (var i = 0; i < 5; i++) Tick();
            Assert.IsTrue(aggregator.IsRefused);
            Assert.AreEqual(0f, Value("A"));
        }

        [Test]
        public void OfTwoWithTheSameOutput_TheFirstIsUsed_ThenTheOtherWhenItIsGone()
        {
            var first = NewAggregator("Out", Start(1f));
            var second = NewAggregator("Out", Start(2f));
            LogAssert.Expect(LogType.Error, new Regex("same output"));
            Ready();
            Tick();
            Assert.IsTrue(second.IsRefused);
            Assert.AreEqual(1f, Value("Out"));

            Unregister(first);
            Tick();
            Assert.IsFalse(second.IsRefused);
            Assert.AreEqual(2f, Value("Out"));
        }

        [Test]
        public void AVeryLongChain_IsComputed()
        {
            const int count = 5000;
            for (var i = count; i > 0; i--) NewAggregator($"Chain{i}", Start($"Chain{i - 1}"), Add(1f));
            Ready();
            Tick();
            Assert.AreEqual(count, Value($"Chain{count}"));
        }

        [Test]
        public void RandomGraphs_GiveTheSameResultAsComputingThemInOrder()
        {
            var random = new System.Random(7);
            for (var round = 0; round < 30; round++)
            {
                SetUp();
                const int count = 12;
                // Each one uses inputs or earlier results. They are created in a random order.
                var descriptions = Enumerable.Range(0, count).Select(i => (index: i, a: random.Next(-3, i), b: random.Next(-3, i), operation: random.Next(3))).ToList();
                string NameOf(int index) => index < 0 ? $"In{-index}" : $"R{index}";
                foreach (var (index, a, b, operation) in descriptions.OrderBy(_ => random.Next()))
                {
                    NewAggregator(NameOf(index), Start(NameOf(a)), Of((HVRVixxyAggregatorOperation)(operation + 1), NameOf(b)));
                }
                Ready();
                for (var change = 0; change < 4; change++)
                {
                    var values = new Dictionary<int, float>();
                    for (var input = 1; input <= 3; input++)
                    {
                        values[-input] = (float)random.NextDouble();
                        Submit(NameOf(-input), values[-input]);
                    }
                    Tick();
                    foreach (var (index, a, b, operation) in descriptions)
                    {
                        values[index] = operation == 0 ? values[a] + values[b] : operation == 1 ? values[a] - values[b] : values[a] * values[b];
                        Assert.AreEqual(values[index], Value(NameOf(index)), 1e-3f * Mathf.Max(1f, Mathf.Abs(values[index])), $"Round {round}, result {index}");
                    }
                }
            }
        }

        // ---------- life ----------

        [Test]
        public void OnceRemoved_ItNoLongerComputes()
        {
            var aggregator = NewAggregator("Out", Start("A"));
            Ready();
            Tick();
            Unregister(aggregator);
            Submit("A", 1f);
            Tick();
            Assert.AreEqual(0f, Value("Out"));
        }

        /// The wearer's variables are kept when they change their avatar.
        [Test]
        public void WhenTheOrchestratorIsDestroyed_NothingListensAnymore()
        {
            NewUnusedAggregator("Out", Start("A"), Add("B"));
            Ready();
            Tick();
            var orchestrator = Orchestrator();
            orchestrator.gameObject.SetActive(true);
            _avatar.SetActive(true);
            LogAssert.ignoreFailingMessages = true; // This avatar is not a complete one
            Object.DestroyImmediate(_avatar);
            LogAssert.ignoreFailingMessages = false;
            foreach (var address in new[] { "A", "B", "Out" }) Assert.AreEqual(0, _store._addressIdToListenerState[Id(address)].GetListenersCount(), address);
        }

        [Test]
        public void ChangingTheStepsInPlayMode_IsTakenIntoAccount()
        {
            var aggregator = NewAggregator("Out", Start("A"));
            Ready();
            Submit("A", 0.5f);
            Tick();
            aggregator.Variable.steps = new[] { Start("A"), Add(1f), Multiply(2f) };
            aggregator.DebugOnly_ReBake();
            Tick();
            Assert.AreEqual(3f, Value("Out"), 1e-5f);

            Listen("Other");
            aggregator.Variable.output.path = Name("Other");
            aggregator.DebugOnly_ReBake();
            Submit("A", 1f);
            Tick();
            Assert.AreEqual(4f, Value("Other"), 1e-5f);
            Assert.AreEqual(3f, Value("Out"), 1e-5f, "the previous output does not change anymore");
        }

        [Test]
        public void Outside_AnAvatar_ItInitializesByItself()
        {
            var go = New("Aggregator outside", null);
            go.SetActive(false);
            var aggregator = go.AddComponent<HVRVixxyAggregator>();
            aggregator.variables[0].steps = new[] { Start("SceneA"), Add(1f) };
            aggregator.variables[0].output.path = Name("SceneOut");
            go.SetActive(true);
            Assert.IsTrue(aggregator.IsInitialized);
            var store = AcquisitionService.SceneInstance.VariableStore;
            store.RegisterAddresses(new[] { Id("SceneOut") }, (_, _) => { });
            store.Submit(Id("SceneA"), 0.5f);
            aggregator.orchestrator.SimulateTick();
            Assert.AreEqual(1.5f, store.GetValue(Id("SceneOut")), 1e-5f);
        }

        [Test]
        public void Changing_DoesNotAllocate()
        {
            NewAggregator("C", Start("B"), Remap(0f, 2f, -1f, 1f, true), Abs());
            NewAggregator("B", Start("A"), CurveUpAndDown(), Multiply("A"), Add("A"));
            Ready();
            var orchestrator = Orchestrator();
            var id = Id("A");
            var value = 0f;
            void Change()
            {
                value = value > 0.9f ? 0f : value + 0.1f;
                _store.Submit(id, value);
                orchestrator.SimulateTick();
            }
            for (var i = 0; i < 20; i++) Change();
            Assert.That(() => { for (var i = 0; i < 20; i++) Change(); }, Is.Not.AllocatingGCMemory());
        }

        // ---------- results which nothing uses ----------

        [Test]
        public void WhatNothingUses_IsNotComputed_EvenAsAChain()
        {
            var first = NewUnusedAggregator("B", Start("A"), Add(1f));
            var second = NewUnusedAggregator("C", Start("B"), Add(1f));
            Ready();
            Submit("A", 1f);
            Tick();
            Submit("A", 0.5f);
            Tick();
            Assert.IsFalse(first.IsUsed || second.IsUsed);
            Assert.AreEqual((0f, 0f), (Value("B"), Value("C")));
            Assert.AreEqual(new[] { 0f, 0f }, first.LineResults);
        }

        [Test]
        public void OnlyWhatLeadsToAUsedResult_IsComputed()
        {
            var needed = NewUnusedAggregator("B", Start("A"));
            var branch = NewUnusedAggregator("Branch", Start("B"));
            NewUnusedAggregator("C", Start("B"), Multiply(0.5f));
            var control = NewControl("C", 0f, 1f);
            Ready();
            Submit("A", 1f);
            Tick();
            Assert.AreEqual(0.5f, control.ActuatedValue, 1e-5f);
            Assert.IsTrue(needed.IsUsed);
            Assert.IsFalse(branch.IsUsed);
            Assert.AreEqual(0f, Value("Branch"));
        }

        [Test]
        public void WhenSomethingStartsToListen_ItGetsTheResultOfNow_AndWhenItStops_ItIsNoLongerComputed()
        {
            var first = NewUnusedAggregator("B", Start("A"));
            NewUnusedAggregator("C", Start("B"), Add(1f));
            Ready();
            Submit("A", 0.25f);
            Tick();
            Tick();

            var received = new List<float>();
            void Received(int _, float value) => received.Add(value);
            _store.RegisterAddresses(new[] { Id("C") }, Received);
            Tick();
            CollectionAssert.AreEqual(new[] { 1.25f }, received);

            _store.UnregisterAddresses(new[] { Id("C") }, Received);
            Submit("A", 0.75f);
            Tick();
            Assert.IsFalse(first.IsUsed);
            Assert.AreEqual(1.25f, Value("C"));

            _store.RegisterAddresses(new[] { Id("C") }, Received);
            Tick();
            CollectionAssert.AreEqual(new[] { 1.25f, 1.75f }, received);
        }

        [Test]
        public void WhenTheOneWhichNeededIt_IsGone_ItIsNoLongerUsed()
        {
            var first = NewUnusedAggregator("B", Start("A"));
            var second = NewAggregator("C", Start("B"));
            Ready();
            Tick();
            Assert.IsTrue(first.IsUsed);
            Unregister(second);
            Tick();
            Assert.IsFalse(first.IsUsed);
        }

        [Test]
        public void ALoopWhichNothingUses_IsStillLogged()
        {
            var aggregator = NewUnusedAggregator("Out", Start("Out"));
            LogAssert.Expect(LogType.Error, new Regex("ignored"));
            Ready();
            Tick();
            Assert.IsTrue(aggregator.IsRefused);
            Assert.IsFalse(aggregator.IsUsed);
        }

        /// Which ones are used is compared with following the needs from each result which has a listener.
        [Test]
        public void RandomGraphs_ComputeExactlyWhatIsNeeded()
        {
            var random = new System.Random(11);
            for (var round = 0; round < 30; round++)
            {
                SetUp();
                const int count = 14;
                var inputs = Enumerable.Range(0, count).Select(i => new[] { random.Next(-3, i), random.Next(-3, i) }).ToArray();
                string NameOf(int index) => index < 0 ? $"In{-index}" : $"R{index}";
                var aggregators = new Tested[count];
                foreach (var i in Enumerable.Range(0, count).OrderBy(_ => random.Next()).ToList()) aggregators[i] = NewUnusedAggregator(NameOf(i), Start(NameOf(inputs[i][0])), Add(NameOf(inputs[i][1])));
                Ready();
                var needed = new HashSet<int>();
                void Need(int index)
                {
                    if (index < 0 || !needed.Add(index)) return;
                    foreach (var input in inputs[index]) Need(input);
                }
                for (var change = 0; change < 3; change++)
                {
                    Tick();
                    CollectionAssert.AreEqual(Enumerable.Range(0, count).Select(needed.Contains), aggregators.Select(aggregator => aggregator.IsUsed), $"Round {round}");
                    var listened = random.Next(count);
                    Listen(NameOf(listened));
                    Need(listened);
                }
            }
        }

        // ---------- several values in one component ----------

        private HVRVixxyAggregator NewComponent(params HVRVixxyAggregatorVariable[] variables)
        {
            var component = New("Several", _avatar.transform).AddComponent<HVRVixxyAggregator>();
            component.variables = variables;
            return component;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SeveralVariables_CanUseEachOther_WhateverTheirOrder(bool reversed)
        {
            var variables = new[] { NewVariable("B", Start("A"), Add(1f)), NewVariable("C", Start("B"), Multiply(2f)), NewVariable("Unused", Start("C")) };
            var component = NewComponent(reversed ? variables.Reverse().ToArray() : variables);
            var control = NewControl("C", 0f, 10f);
            Ready();
            Submit("A", 0.5f);
            Tick();
            Assert.AreEqual(3f, Value("C"), 1e-5f);
            Assert.AreEqual(3f, control.ActuatedValue * 1f, 1e-4f);
            Assert.AreEqual(1, component.Calculations.Count(calculation => !calculation.IsUsed));
            CollectionAssert.AreEqual(new[] { Id("A") }, Orchestrator()._toBeNetworked.Select(networked => networked.addressId), "B and C are computed by everyone");

            // Changing them in Play Mode must not make the results networked either
            component.DebugOnly_ReBake();
            Submit("A", 1f);
            Tick();
            Assert.AreEqual(4f, Value("C"), 1e-5f);
            CollectionAssert.AreEqual(new[] { Id("A") }, Orchestrator()._toBeNetworked.Select(networked => networked.addressId));
        }

        [Test]
        public void OfTwoVariablesWithTheSameOutput_TheFirstIsUsed()
        {
            var component = NewComponent(NewVariable("Out", Start(1f)), NewVariable("Out", Start(2f)));
            Listen("Out");
            LogAssert.Expect(LogType.Error, new Regex("same output"));
            Ready();
            Tick();
            Assert.AreEqual(1f, Value("Out"));
            component.DebugOnly_ReBake();
            Tick(); // Not logged again
            Assert.IsTrue(component.Calculations[1].IsRefused);
        }

        [Test]
        public void AVariableWithoutOutput_DoesNotStopTheOthers_AndThereMayBeNone()
        {
            NewComponent();
            NewComponent(NewVariable("", Start("A")), NewVariable("Out", Start(2f)));
            Listen("Out");
            Ready();
            Tick();
            Assert.AreEqual(2f, Value("Out"));
            Assert.IsEmpty(Orchestrator()._toBeNetworked);
        }

        // ---------- networking ----------

        [Test]
        public void OnlyInputsThatOthersCannotKnow_AreNetworked()
        {
            NewMeasure("Measured");
            NewAggregator("Middle", Start("A"));
            NewAggregator("Out", Start("Middle"), Add("Measured"), Add("B"));
            var last = NewAggregator("Voice", Start("A"));
            last.Variable.steps = last.Variable.steps.Append(new HVRVixxyAggregatorStep { operation = HVRVixxyAggregatorOperation.Add, address = new HVRAddressSelector { path = HVRAddress.System.User.VoiceGain.address } }).ToArray();
            var control = NewControl("Out", 0f, 1f);
            control.networked = true;
            Ready();
            CollectionAssert.AreEquivalent(new[] { Id("A"), Id("B") }, Orchestrator()._toBeNetworked.Select(variable => variable.addressId).ToArray());
            Assert.IsFalse(control.Networked);
        }

        [Test]
        public void AControlWithTheSameAddressAsAnInput_IsStillNetworked()
        {
            NewAggregator("Out", Start("A"));
            var control = NewControl("A", 0f, 3f);
            control.networked = true;
            Ready();
            Assert.IsTrue(control.Networked);
            var variable = Orchestrator()._toBeNetworked.Single();
            Assert.AreEqual(0f, variable.min);
            Assert.AreEqual(3f, variable.max);
        }

        [Test]
        public void TheRangeOfAnInput_IsTheOneWhichWasChosen()
        {
            var aggregator = NewAggregator("Out", Start("A"), Add("B"));
            aggregator.Variable.inputRanges = new[] { new HVRVixxyAggregatorInputRange { address = Name("A"), min = 1f, max = -1f } };
            Ready();
            var a = Orchestrator()._toBeNetworked.Single(variable => variable.addressId == Id("A"));
            Assert.AreEqual((-1f, 1f), (a.min, a.max), "reversed ranges are put in order");
            var b = Orchestrator()._toBeNetworked.Single(variable => variable.addressId == Id("B"));
            Assert.AreEqual((0f, 1f), (b.min, b.max));
        }

        private HVRVixxyAggregatorInputRange[] NotSynced(string address, float min, float max) => new[] { new HVRVixxyAggregatorInputRange { address = Name(address), min = min, max = max, notSynced = true } };

        [Test]
        public void AnInputWhichIsNotSynced_IsNotNetworked_ButStillUsed()
        {
            NewAggregator("Out", Start("A"), Add("B")).Variable.inputRanges = NotSynced("A", 0f, 5f);
            Ready();
            CollectionAssert.AreEqual(new[] { Id("B") }, Orchestrator()._toBeNetworked.Select(variable => variable.addressId));
            Submit("A", 3f);
            Tick();
            Assert.AreEqual(3f, Value("Out"));
        }

        /// The range must be the largest one whichever comes first, otherwise the others would get another result.
        [TestCase(false)]
        [TestCase(true)]
        public void AnInputWhichIsNotSynced_IsStillNetworked_WhenAnotherVariableNeedsIt(bool isFirst)
        {
            var synced = NewVariable("Synced", Start("A"));
            var notSynced = NewVariable("Not synced", Start("A"));
            notSynced.inputRanges = NotSynced("A", -2f, 5f);
            NewComponent(isFirst ? new[] { notSynced, synced } : new[] { synced, notSynced });
            Ready();
            var variable = Orchestrator()._toBeNetworked.Single();
            Assert.AreEqual((Id("A"), -2f, 5f), (variable.addressId, variable.min, variable.max));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnInputWhichIsNotSynced_FollowsTheControlWithThatAddress(bool isControlNetworked)
        {
            NewAggregator("Out", Start("A")).Variable.inputRanges = NotSynced("A", 0f, 5f);
            var control = NewControl("A", 0f, 3f);
            control.networked = isControlNetworked;
            Ready();
            Assert.AreEqual(isControlNetworked ? 1 : 0, Orchestrator()._toBeNetworked.Count);
            if (isControlNetworked) Assert.AreEqual(5f, Orchestrator()._toBeNetworked[0].max);
        }

        /// The others receive a value limited to the range, so the wearer has to use the same one.
        [Test]
        public void NetworkedInputs_AreLimitedToTheirRange()
        {
            NewAggregator("Out", Start("A"));
            Ready();
            Submit("A", 5f);
            Tick();
            Assert.AreEqual(1f, Value("Out"));
            Submit("A", -5f);
            Tick();
            Assert.AreEqual(0f, Value("Out"));
        }

        [Test]
        public void Remotes_ComputeTheSameResultAsTheWearer()
        {
            var wearerStore = AcquisitionService.SceneInstance.VariableStore;
            var wearer = NewAvatar(wearerStore);
            var remote = NewAvatar(_store);
            var controls = new List<HVRVixxyControl>();
            foreach (var avatar in new[] { wearer, remote })
            {
                NewAggregatorIn(avatar, "Net difference", Start("NetA"), Subtract("NetB")).Variable.inputRanges = new[] { new HVRVixxyAggregatorInputRange { address = Name("NetB"), min = -1f, max = 1f } };
                NewAggregatorIn(avatar, "Net out", Start("Net difference"), Remap(-1f, 2f, 0f, 1f, true));
                var control = NewControl("Net out", 0f, 1f);
                control.networked = true;
                control.transform.SetParent(avatar.transform);
                controls.Add(control);
                Ready(avatar);
            }

            var transmitter = new Transmitter();
            var sender = new HVRVariableNetworking.HVRVariableBehaviour_Wearer(NewNetworking(wearerStore, transmitter));
            foreach (var variable in Orchestrator(wearer)._toBeNetworked)
            {
                sender.RequireVariable(new HVRVariable { addressId = variable.addressId, initialValue = wearerStore.GetValue(variable.addressId), variableTypeCode = HVRVariableTypeCode.Float, min = variable.min, max = variable.max });
            }
            transmitter.receiver = new HVRVariableNetworking.HVRVariableBehaviour_Remote(NewNetworking(_store, null));
            sender.OnResyncEveryoneRequested();

            var random = new System.Random(3);
            for (var change = 0; change < 10; change++)
            {
                wearerStore.Submit(Id("NetA"), (float)random.NextDouble() * 1.5f);
                wearerStore.Submit(Id("NetB"), (float)random.NextDouble() * 2f - 1f);
                for (var tick = 0; tick < 20; tick++)
                {
                    Orchestrator(wearer).SimulateTick();
                    sender.Update(0.1f);
                    transmitter.receiver.Update(0.1f);
                    Orchestrator(remote).SimulateTick();
                }
                Assert.AreEqual(wearerStore.GetValue(Id("Net out")), Value("Net out"), 0.01f, $"Change {change}");
                Assert.AreEqual(controls[0].ActuatedValue, controls[1].ActuatedValue, 0.01f, $"Change {change}");
            }
            Assert.Greater(transmitter.packets, 5);
        }

        private class Transmitter : IHVRTransmitter
        {
            public HVRVariableNetworking.HVRVariableBehaviour_Remote receiver;
            public int packets;

            public void NetworkMessageSend(byte[] buffer = null, DeliveryMethod deliveryMethod = DeliveryMethod.Unreliable, ushort[] recipients = null) => Deliver(buffer);
            public void ServerReductionSystemMessageSend(byte[] buffer = null) => Deliver(buffer);

            private void Deliver(byte[] buffer)
            {
                packets++;
                receiver?.OnPacketReceived(0, new ArraySegment<byte>((byte[])buffer.Clone()));
            }
        }

        // ---------- helpers ----------

        private GameObject New(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent);
            _toDestroy.Add(go);
            return go;
        }

        /// Never active: what runs is what the tests call.
        private GameObject NewAvatar(HVRVariableStore store)
        {
            _uniqueNumber++;
            var go = New("Avatar", null);
            go.SetActive(false);
            go.AddComponent<BasisAvatar>().IsOwnedLocally = true; // Otherwise the orchestrator looks for the player wearing it
            var comms = go.AddComponent<HVRAvatarComms>();
            typeof(HVRAvatarComms).GetProperty(nameof(HVRAvatarComms.VariableStore)).SetValue(comms, store);
            return go;
        }

        private HVRVariableNetworking NewNetworking(HVRVariableStore store, IHVRTransmitter transmitter)
        {
            var holder = New("Networking", null);
            holder.SetActive(false);
            var comms = holder.AddComponent<HVRAvatarComms>();
            typeof(HVRAvatarComms).GetProperty(nameof(HVRAvatarComms.VariableStore)).SetValue(comms, store);
            var networking = holder.AddComponent<HVRVariableNetworking>();
            networking.comms = comms;
            networking.isWearer = transmitter != null;
            networking.transmitter = transmitter;
            return networking;
        }

        private Tested NewAggregator(string output, params HVRVixxyAggregatorStep[] steps)
        {
            if (output != "") _store.RegisterAddresses(new[] { Id(output) }, (_, _) => { }); // Otherwise it would not be computed
            return NewUnusedAggregator(output, steps);
        }

        private Tested NewUnusedAggregator(string output, params HVRVixxyAggregatorStep[] steps) => NewAggregatorIn(_avatar, output, steps);

        private Tested NewAggregatorIn(GameObject avatar, string output, params HVRVixxyAggregatorStep[] steps)
        {
            var aggregator = New(output, avatar.transform).AddComponent<HVRVixxyAggregator>();
            aggregator.variables = new[] { NewVariable(output, steps) };
            return new Tested(aggregator);
        }

        private HVRVixxyAggregatorVariable NewVariable(string output, params HVRVixxyAggregatorStep[] steps)
        {
            return new HVRVixxyAggregatorVariable { steps = steps, output = new HVRAddressSelector { path = output == "" ? "" : Name(output) } };
        }

        /// A component with one value
        private class Tested
        {
            private readonly HVRVixxyAggregator _component;
            public Tested(HVRVixxyAggregator component) { _component = component; }

            public HVRVixxyAggregatorVariable Variable => _component.variables[0];
            public HVRVixxyAggregatorCalculation Calculation => _component.Calculations[0];
            public float[] LineResults => Calculation.LineResults;
            public bool IsRefused => Calculation.IsRefused;
            public bool IsUsed => Calculation.IsUsed;
            public bool IsInitialized => _component.IsInitialized;
            public void DebugOnly_ReBake() => _component.DebugOnly_ReBake();
        }

        private HVRVixxyControl NewControl(string address, float low, float high)
        {
            var control = New("Control", _avatar.transform).AddComponent<HVRVixxyControl>();
            control.networked = false;
            control.address.path = Name(address);
            control.choices = new[] { new HVRVixxyChoiceControl { value = low }, new HVRVixxyChoiceControl { value = high } };
            return control;
        }

        private void NewMeasure(string address)
        {
            var measure = New("Measure", _avatar.transform).AddComponent<HVRMeasure>();
            measure.valueAddress = new HVRAddressSelectorToggle { isActive = true, address = new HVRAddressSelector { path = Name(address) } };
        }

        private void Ready() => Ready(_avatar);

        /// What HVRAvatarComms does when the avatar is ready.
        private static void Ready(GameObject avatar)
        {
            foreach (var initializable in avatar.GetComponentsInChildren<IHVRInitializable>(true))
            {
                if (initializable is HVRVixxyAggregator or HVRVixxyControl) initializable.OnHVRAvatarReady(true);
            }
        }

        private HVRVixxyOrchestrator Orchestrator() => Orchestrator(_avatar);
        private static HVRVixxyOrchestrator Orchestrator(GameObject avatar) => avatar.GetComponentInChildren<HVRVixxyOrchestrator>(true);
        private static void Unregister(Tested aggregator) => aggregator.Calculation.Unregister();
        private void Tick() => Orchestrator().SimulateTick();

        /// Names are remembered by the scene from one test to the next.
        private string Name(string address) => $"AggregatorTest/{address}";
        private int Id(string address) => HVRAddress.AddressToId(Name(address));
        private void Submit(string address, float value) => _store.Submit(Id(address), value);
        private float Value(string address) => _store.GetValue(Id(address));

        private List<float> Listen(string address)
        {
            var received = new List<float>();
            _store.RegisterAddresses(new[] { Id(address) }, (_, value) => received.Add(value));
            return received;
        }

        private static float Calculate(HVRVixxyAggregatorStep[] steps, params float[] inputs) => HVRVixxyAggregatorBake.Of(steps).Evaluate(inputs, new float[steps.Length]);

        private HVRVixxyAggregatorStep Of(HVRVixxyAggregatorOperation operation, string address)
        {
            var step = HVRVixxyAggregatorStep.New(operation);
            step.address.path = address == "" ? "" : Name(address);
            return step;
        }

        private static HVRVixxyAggregatorStep Of(HVRVixxyAggregatorOperation operation, float number)
        {
            var step = HVRVixxyAggregatorStep.New(operation);
            step.operand = HVRVixxyAggregatorOperandKind.Number;
            step.number = number;
            return step;
        }

        private static HVRVixxyAggregatorStep OfLine(HVRVixxyAggregatorOperation operation, int line)
        {
            var step = HVRVixxyAggregatorStep.New(operation);
            step.operand = HVRVixxyAggregatorOperandKind.Line;
            step.line = line;
            return step;
        }

        private HVRVixxyAggregatorStep Start(string address) => Of(HVRVixxyAggregatorOperation.Start, address);
        private static HVRVixxyAggregatorStep Start(float number) => Of(HVRVixxyAggregatorOperation.Start, number);
        private HVRVixxyAggregatorStep Add(string address) => Of(HVRVixxyAggregatorOperation.Add, address);
        private static HVRVixxyAggregatorStep Add(float number) => Of(HVRVixxyAggregatorOperation.Add, number);
        private HVRVixxyAggregatorStep Subtract(string address) => Of(HVRVixxyAggregatorOperation.Subtract, address);
        private static HVRVixxyAggregatorStep Subtract(float number) => Of(HVRVixxyAggregatorOperation.Subtract, number);
        private HVRVixxyAggregatorStep Multiply(string address) => Of(HVRVixxyAggregatorOperation.Multiply, address);
        private static HVRVixxyAggregatorStep Multiply(float number) => Of(HVRVixxyAggregatorOperation.Multiply, number);
        /// 0 at 0, 1 at 0.5, 0 at 1, in straight lines
        private static HVRVixxyAggregatorStep CurveUpAndDown()
        {
            var step = HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Curve);
            step.curve = new AnimationCurve(new Keyframe(0f, 0f, 2f, 2f), new Keyframe(0.5f, 1f, 2f, -2f), new Keyframe(1f, 0f, -2f, -2f));
            return step;
        }

        private static HVRVixxyAggregatorStep Abs() => HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Absolute);

        private static HVRVixxyAggregatorStep Remap(float fromMin, float fromMax, float toMin, float toMax, bool clamp)
        {
            var step = HVRVixxyAggregatorStep.New(HVRVixxyAggregatorOperation.Remap);
            step.fromMin = fromMin;
            step.fromMax = fromMax;
            step.toMin = toMin;
            step.toMax = toMax;
            step.clamp = clamp;
            return step;
        }
    }
}
