using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.LayeredControl;
using HVR.Basis.Comms;
using HVR.Vixxy;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// What face tracking does to the blendshapes of an avatar: from the values in the variable store to the weights on the renderers.
    public class FaceTrackingBlendshapeTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Jaw = "FT/v2/TestJaw";
        private const string Smile = "FT/v2/TestSmile";
        private const string Funnel = "FT/v2/TestFunnel";

        private readonly List<Object> _toDestroy = new();
        private GameObject _avatar;
        private HVRVariableStore _store;
        private FaceTrackingActivityRelay _relay;
        private BlendshapeActuation _actuation;
        private bool _isWearer;

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _toDestroy) if (o != null) Object.DestroyImmediate(o);
            _toDestroy.Clear();
            foreach (var orchestrator in Object.FindObjectsByType<HVRVixxyOrchestrator>(FindObjectsInactive.Include)) Object.DestroyImmediate(orchestrator.gameObject);
        }

        // ---------- from the value to the weight ----------

        [TestCase(0f, 1f, 0f, 1f, 0.25f, 25f)]
        [TestCase(0f, 1f, 0f, 1f, -3f, 0f, Description = "below the range")]
        [TestCase(0f, 1f, 0f, 1f, 3f, 100f, Description = "above the range")]
        [TestCase(0f, -1f, 0f, 1f, -0.4f, 40f, Description = "from 0 to -1")]
        [TestCase(0f, -1f, 0f, 1f, 0.4f, 0f, Description = "from 0 to -1, on the other side")]
        [TestCase(0.75f, 0f, 0f, 1f, 0f, 100f, Description = "eyelid: closed at 0")]
        [TestCase(0.75f, 0f, 0f, 1f, 0.75f, 0f, Description = "eyelid: open at 0.75")]
        [TestCase(0f, 1f, 1f, 0f, 0.25f, 75f, Description = "inverted output")]
        [TestCase(0f, 1f, 0f, 0.5f, 1f, 50f, Description = "half the output")]
        [TestCase(0f, 1f, 0f, 2f, 0.75f, 100f, Description = "the output is limited to a full blendshape")]
        [TestCase(0.5f, 0.5f, 0.2f, 1f, 0.5f, 20f, Description = "a range without a length gives its start")]
        public void A_value_becomes_a_weight(float inStart, float inEnd, float outStart, float outEnd, float value, float expected)
        {
            var face = NewFace("jaw");
            NewActuation(false, new[] { face }, Definition(Jaw, inStart, inEnd, outStart, outEnd, "jaw"));
            StartTracking();
            Submit(Jaw, value == 0f ? 0.5f : 0f);
            Frame();
            Submit(Jaw, value);
            Frame();
            Assert.AreEqual(expected, Weight(face, "jaw"), 1e-3f);
        }

        [Test]
        public void A_curve_shapes_the_value()
        {
            var face = NewFace("jaw");
            var definition = Definition(Jaw, "jaw");
            definition.useCurve = true;
            definition.curve = AnimationCurve.Constant(0f, 1f, 0.3f);
            NewActuation(false, new[] { face }, definition);
            StartTracking();
            Submit(Jaw, 0.9f);
            Frame();
            Assert.AreEqual(30f, Weight(face, "jaw"), 1e-3f);
        }

        [Test]
        public void An_address_moves_all_its_blendshapes_on_every_renderer()
        {
            var face = NewFace("other", "jaw", "jawTeeth");
            var beard = NewFace("jaw");
            var body = NewFace("other");
            NewActuation(false, new[] { face, beard, body }, Definition(Jaw, "jaw", "jawTeeth", "missing"));
            StartTracking();
            Submit(Jaw, 0.6f);
            Frame();
            Assert.AreEqual(60f, Weight(face, "jaw"), 1e-3f);
            Assert.AreEqual(60f, Weight(face, "jawTeeth"), 1e-3f);
            Assert.AreEqual(60f, Weight(beard, "jaw"), 1e-3f);
            Assert.AreEqual(0f, Weight(face, "other"));
            Assert.AreEqual(0f, Weight(body, "other"));
        }

        [Test]
        public void Only_the_first_match_moves_when_asked()
        {
            var both = NewFace("jawB", "jawA");
            var second = NewFace("jawB");
            var definition = Definition(Jaw, "jawA", "jawB");
            definition.onlyFirstMatch = true;
            NewActuation(false, new[] { both, second }, definition);
            StartTracking();
            Submit(Jaw, 0.6f);
            Frame();
            Assert.AreEqual(60f, Weight(both, "jawA"), 1e-3f);
            Assert.AreEqual(0f, Weight(both, "jawB"));
            Assert.AreEqual(60f, Weight(second, "jawB"), 1e-3f);
        }

        [Test]
        public void An_address_with_two_directions_moves_two_blendshapes()
        {
            var face = NewFace("left", "right");
            NewActuation(false, new[] { face }, Definition(Jaw, 0f, -1f, 0f, 1f, "left"), Definition(Jaw, 0f, 1f, 0f, 1f, "right"));
            StartTracking();
            Submit(Jaw, -0.5f);
            Frame();
            Assert.AreEqual((50f, 0f), (Weight(face, "left"), Weight(face, "right")));
            Submit(Jaw, 0.25f);
            Frame();
            Assert.AreEqual((0f, 25f), (Weight(face, "left"), Weight(face, "right")));
        }

        /// The definitions for SRanipal do this: the funnel also raises the lips.
        [Test]
        public void The_last_value_wins_when_two_addresses_move_the_same_blendshape()
        {
            var face = NewFace("lip");
            NewActuation(false, new[] { face }, Definition(Smile, "lip"), Definition(Funnel, "lip"));
            StartTracking();
            Submit(Smile, 0.2f);
            Submit(Funnel, 0.7f);
            Frame();
            Assert.AreEqual(70f, Weight(face, "lip"), 1e-3f);
            Submit(Funnel, 0.6f);
            Submit(Smile, 0.2f);
            Frame();
            Assert.AreEqual(20f, Weight(face, "lip"), 1e-3f);
            Submit(Funnel, 0.9f);
            Frame();
            Assert.AreEqual(90f, Weight(face, "lip"), 1e-3f);
        }

        // ---------- starting and stopping ----------

        [Test]
        public void Nothing_moves_until_tracking_starts([Values] bool isWearer)
        {
            var face = NewFace("jaw");
            SetWeight(face, "jaw", 30f);
            NewActuation(isWearer, new[] { face }, Definition(Jaw, "jaw"));
            Frame();
            Submit(Jaw, 0.8f);
            Frame();
            Assert.AreEqual(30f, Weight(face, "jaw"));
            StartTracking();
            Frame();
            Assert.AreEqual(30f, Weight(face, "jaw"), "it has no value yet");
            Submit(Jaw, 0.7f);
            Frame();
            Assert.AreEqual(70f, Weight(face, "jaw"), 1e-3f);
        }

        [Test]
        public void Every_blendshape_goes_to_zero_when_tracking_stops([Values] bool isWearer)
        {
            var face = NewFace("jaw", "smile", "unrelated");
            SetWeight(face, "smile", 30f);
            SetWeight(face, "unrelated", 40f);
            NewActuation(isWearer, new[] { face }, Definition(Jaw, "jaw"), Definition(Smile, "smile"));
            StartTracking();
            Submit(Jaw, 0.7f);
            Frame();
            Assert.AreEqual((70f, 30f), (Weight(face, "jaw"), Weight(face, "smile")));

            StopTracking();
            Frame();
            Assert.AreEqual((0f, 0f, 40f), (Weight(face, "jaw"), Weight(face, "smile"), Weight(face, "unrelated")));
            Submit(Jaw, 0.9f);
            Frame();
            Assert.AreEqual(0f, Weight(face, "jaw"), "tracking is not active");

            StartTracking();
            Submit(Jaw, 0.5f);
            Frame();
            Assert.AreEqual((50f, 0f), (Weight(face, "jaw"), Weight(face, "smile")));
        }

        [Test]
        public void Default_values_apply_when_the_tracking_of_the_wearer_starts()
        {
            var face = NewFace("lid");
            NewActuation(true, new[] { face }, new[] { new AddressOverride { address = Jaw, overrideDefaultValue = true, defaultValue = 0.8f } }, Definition(Jaw, "lid"));
            StartTracking();
            Frame();
            Assert.AreEqual(80f, Weight(face, "lid"), 1e-3f);
        }

        [Test]
        public void Tracking_that_was_already_active_when_the_avatar_loads_is_used()
        {
            var face = NewFace("jaw");
            NewActuation(false, new[] { face }, null, true, Definition(Jaw, "jaw"));
            Submit(Jaw, 0.7f);
            Frame();
            Assert.AreEqual(70f, Weight(face, "jaw"), 1e-3f);
        }

        [Test]
        public void Tracking_that_stops_and_starts_within_a_frame_keeps_only_the_new_values()
        {
            var face = NewFace("jaw", "smile");
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"), Definition(Smile, "smile"));
            StartTracking();
            Submit(Jaw, 0.7f);
            Submit(Smile, 0.7f);
            Frame();
            StopTracking();
            StartTracking();
            Submit(Smile, 0.7f);
            Frame();
            Assert.AreEqual((0f, 70f), (Weight(face, "jaw"), Weight(face, "smile")));
        }

        // ---------- together with what else writes blendshapes: blinking, visemes, idle expressions ----------

        [Test]
        public void A_value_that_does_not_change_leaves_the_blendshape_to_others()
        {
            var face = NewFace("jaw");
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"));
            StartTracking();
            Submit(Jaw, 0.7f);
            Frame();
            SetWeight(face, "jaw", 12f);
            Submit(Jaw, 0.7f);
            Frame();
            Assert.AreEqual(12f, Weight(face, "jaw"));
            Submit(Jaw, 0.6f);
            Frame();
            Assert.AreEqual(60f, Weight(face, "jaw"), 1e-3f);
        }

        [Test]
        public void The_first_value_is_written_even_if_a_blink_was_halfway([Values(0f, 0.3f)] float value)
        {
            var face = NewFace("lid");
            SetWeight(face, "lid", value * 100f);
            NewActuation(false, new[] { face }, Definition(Jaw, "lid"));
            Frame();
            SetWeight(face, "lid", 55f);
            StartTracking();
            Frame();
            Submit(Jaw, value);
            Frame();
            Assert.AreEqual(value * 100f, Weight(face, "lid"), 1e-3f);
        }

        [Test]
        public void A_blink_that_was_halfway_does_not_stay_when_tracking_starts_again()
        {
            var face = NewFace("lid");
            NewActuation(false, new[] { face }, Definition(Jaw, "lid"));
            StartTracking();
            Submit(Jaw, 0.5f);
            Frame();
            StopTracking();
            Frame();
            SetWeight(face, "lid", 55f);
            StartTracking();
            Submit(Jaw, 0f);
            Frame();
            Assert.AreEqual(0f, Weight(face, "lid"));
        }

        [Test]
        public void Stopping_clears_what_others_left_on_the_blendshape()
        {
            var face = NewFace("lid");
            NewActuation(false, new[] { face }, Definition(Jaw, "lid"));
            StartTracking();
            Submit(Jaw, 0f);
            Frame();
            SetWeight(face, "lid", 55f);
            StopTracking();
            Frame();
            Assert.AreEqual(0f, Weight(face, "lid"));
            // From here, it belongs to the others.
            SetWeight(face, "lid", 35f);
            Frame();
            Frame();
            Assert.AreEqual(35f, Weight(face, "lid"));
        }

        [Test]
        public void Stopping_clears_a_blendshape_which_had_no_value_this_time()
        {
            var face = NewFace("lid");
            NewActuation(false, new[] { face }, Definition(Jaw, "lid"));
            for (var i = 0; i < 2; i++)
            {
                StartTracking();
                Frame();
                SetWeight(face, "lid", 55f);
                StopTracking();
                Frame();
                Assert.AreEqual(0f, Weight(face, "lid"));
            }
        }

        // ---------- within a frame ----------

        [Test]
        public void A_value_from_the_network_shows_in_the_frame_it_arrives()
        {
            var face = NewFace("jaw");
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"));
            StartTracking();
            for (var i = 1; i <= 5; i++)
            {
                HVRCommsUpdateDriver.SimulateActuators();
                Submit(Jaw, i / 10f);
                HVRCommsUpdateDriver.SimulateVariableNetworking();
                Assert.AreEqual(i * 10f, Weight(face, "jaw"), 1e-3f);
            }
            HVRCommsUpdateDriver.SimulateActuators();
            StopTracking();
            HVRCommsUpdateDriver.SimulateVariableNetworking();
            Assert.AreEqual(0f, Weight(face, "jaw"));
        }

        [Test]
        public void A_value_from_a_device_shows_as_soon_as_the_actuators_ran()
        {
            var face = NewFace("jaw");
            NewActuation(true, new[] { face }, Definition(Jaw, "jaw"));
            StartTracking();
            Submit(Jaw, 0.4f);
            HVRCommsUpdateDriver.SimulateActuators();
            Assert.AreEqual(40f, Weight(face, "jaw"), 1e-3f);
        }

        // ---------- things that go away ----------

        [Test]
        public void A_destroyed_renderer_does_not_stop_the_others()
        {
            var accessory = NewFace("jaw");
            var face = NewFace("jaw");
            NewActuation(false, new[] { accessory, face }, Definition(Jaw, "jaw"));
            StartTracking();
            Submit(Jaw, 0.4f);
            Frame();
            Object.DestroyImmediate(accessory);
            using (new NoWarnings())
            {
                Submit(Jaw, 0.6f);
                Frame();
                Assert.AreEqual(60f, Weight(face, "jaw"), 1e-3f);
                StopTracking();
                Frame();
                Assert.AreEqual(0f, Weight(face, "jaw"));
                StartTracking();
                Submit(Jaw, 0.3f);
                Frame();
                Assert.AreEqual(30f, Weight(face, "jaw"), 1e-3f);
            }
        }

        [Test]
        public void An_avatar_can_be_hidden_and_shown_again()
        {
            var face = NewFace("jaw");
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"));
            StartTracking();
            Submit(Jaw, 0.4f);
            Frame();
            _avatar.SetActive(false);
            Frame();
            Submit(Jaw, 0.6f);
            Frame();
            _avatar.SetActive(true);
            Frame();
            Assert.AreEqual(60f, Weight(face, "jaw"), 1e-3f);
        }

        [Test]
        public void A_destroyed_actuation_leaves_the_face_at_zero()
        {
            var face = NewFace("jaw");
            SetWeight(face, "jaw", 30f);
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"));
            StartTracking();
            Submit(Jaw, 0.4f);
            Frame();
            Object.DestroyImmediate(_actuation.gameObject);
            Frame();
            Submit(Jaw, 0.6f);
            Frame();
            Assert.AreEqual(0f, Weight(face, "jaw"));
        }

        // ---------- the setting ----------

        [Test]
        public void Nothing_moves_while_face_tracking_is_switched_off([Values] bool isWearer)
        {
            var face = NewFace("jaw");
            NewActuation(isWearer, new[] { face }, Definition(Jaw, "jaw"));
            StartTracking();
            Submit(Jaw, 0.4f);
            Frame();
            _actuation.enabled = false;
            Frame();
            Assert.AreEqual(0f, Weight(face, "jaw"));
            Submit(Jaw, 0.6f);
            Frame();
            Assert.AreEqual(0f, Weight(face, "jaw"));
            _actuation.enabled = true;
            Submit(Jaw, 0.7f);
            Frame();
            Assert.AreEqual(70f, Weight(face, "jaw"), 1e-3f);
        }

        [Test]
        public void The_latest_values_show_as_soon_as_face_tracking_is_switched_on_again()
        {
            var face = NewFace("jaw", "smile");
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"), Definition(Smile, "smile"));
            _actuation.enabled = false;
            StartTracking();
            Submit(Jaw, 0.4f);
            Frame();
            Assert.AreEqual(0f, Weight(face, "jaw"));
            _actuation.enabled = true;
            Frame();
            Assert.AreEqual((40f, 0f), (Weight(face, "jaw"), Weight(face, "smile")));

            _actuation.enabled = false;
            StopTracking();
            _actuation.enabled = true;
            Frame();
            Assert.AreEqual(0f, Weight(face, "jaw"), "tracking is not active");
        }

        [Test]
        public void Switching_off_face_tracking_which_never_started_leaves_the_face_as_it_was_made()
        {
            var face = NewFace("jaw");
            SetWeight(face, "jaw", 30f);
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"));
            Frame();
            _actuation.enabled = false;
            Frame();
            Assert.AreEqual(30f, Weight(face, "jaw"));
        }

        [Test]
        public void Tracking_which_only_happened_while_switched_off_leaves_the_face_as_it_was_made()
        {
            var face = NewFace("jaw");
            SetWeight(face, "jaw", 30f);
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"));
            _actuation.enabled = false;
            StartTracking();
            Submit(Jaw, 0.5f);
            Frame();
            StopTracking();
            Frame();
            Assert.AreEqual(30f, Weight(face, "jaw"));
            _actuation.enabled = true;
            StartTracking();
            Frame();
            Assert.AreEqual(30f, Weight(face, "jaw"), "the value was from before");
        }

        // ---------- layers ----------

        [Test]
        public void Tracking_has_no_layers_without_a_control_on_the_same_blendshape()
        {
            var face = NewFace("jaw", "smile", "unrelated");
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"), Definition(Smile, "smile"));
            StartTracking();
            Submit(Jaw, 0.5f);
            Frame();
            Assert.IsFalse(_avatar.TryGetComponent<BasisLayeredControl>(out _));

            NewControl(face, "unrelated", null);
            NewControl(face, "smile", null);
            Submit(Jaw, 0.25f);
            Submit(Smile, 0.75f);
            Frame();
            var layers = _avatar.GetComponent<BasisLayeredControl>().RuntimeProperties.ToDictionary(property => property.accessor[0].name, property => property.overrides.Count);
            CollectionAssert.AreEquivalent(new Dictionary<string, int> { { "unrelated", 1 }, { "smile", 3 } }, layers);
            Assert.AreEqual((25f, 75f), (Weight(face, "jaw"), Weight(face, "smile")));
        }

        [Test]
        public void Layers_are_not_added_again_when_tracking_starts_again()
        {
            var face = NewFace("lip");
            NewActuation(false, new[] { face }, Definition(Smile, "lip", "lip"), Definition(Funnel, "lip"));
            NewControl(face, "lip", null);
            for (var i = 0; i < 5; i++)
            {
                StartTracking();
                Submit(Smile, 0.5f);
                Frame();
                Assert.AreEqual(50f, Weight(face, "lip"), 1e-3f);
                _actuation.enabled = false;
                Frame();
                _actuation.enabled = true;
                Frame();
                StopTracking();
                Frame();
            }
            var property = _avatar.GetComponent<BasisLayeredControl>().RuntimeProperties.Single();
            Assert.AreEqual(3, property.overrides.Count, "the control, one for the values, and one to go back to 0");

            Object.DestroyImmediate(_actuation.gameObject);
            Assert.AreEqual(2, property.overrides.Count);
        }

        [Test]
        public void A_shared_blendshape_can_be_switched_off_and_on([Values] bool madeWhileOff)
        {
            var face = NewFace("smile");
            NewActuation(false, new[] { face }, Definition(Smile, "smile"));
            if (!madeWhileOff) Set(NewControl(face, "smile", null), 1f);
            StartTracking();
            Submit(Smile, 0.3f);
            Frame();
            _actuation.enabled = false;
            if (madeWhileOff) Set(NewControl(face, "smile", null), 1f);
            Frame();
            Assert.AreEqual(80f, Weight(face, "smile"), 1e-3f);
            Submit(Smile, 0.4f);
            Frame();
            Assert.AreEqual(80f, Weight(face, "smile"), 1e-3f);
            _actuation.enabled = true;
            Frame();
            Assert.AreEqual(40f, Weight(face, "smile"), 1e-3f);
        }

        [Test]
        public void A_value_from_the_network_shows_in_the_frame_it_arrives_on_a_shared_blendshape()
        {
            var face = NewFace("jaw");
            NewActuation(false, new[] { face }, Definition(Jaw, "jaw"));
            NewControl(face, "jaw", null);
            StartTracking();
            for (var i = 1; i <= 5; i++)
            {
                HVRCommsUpdateDriver.SimulateActuators();
                Submit(Jaw, i / 10f);
                HVRCommsUpdateDriver.SimulateVariableNetworking();
                Assert.AreEqual(i * 10f, Weight(face, "jaw"), 1e-3f);
            }
        }

        [Test]
        public void Tracking_is_above_a_control_which_shows_again_when_tracking_stops()
        {
            var face = NewFace("smile");
            NewActuation(false, new[] { face }, Definition(Smile, "smile"));
            var control = NewControl(face, "smile", null);
            Set(control, 1f);
            Frame();
            Assert.AreEqual(80f, Weight(face, "smile"), 1e-3f, "tracking is not active");
            StartTracking();
            Frame();
            Assert.AreEqual(80f, Weight(face, "smile"), 1e-3f, "it has no value yet");
            Submit(Smile, 0.3f);
            Frame();
            Assert.AreEqual(30f, Weight(face, "smile"), 1e-3f);
            Set(control, 0f);
            Set(control, 1f);
            Frame();
            Assert.AreEqual(30f, Weight(face, "smile"), 1e-3f);
            StopTracking();
            Frame();
            Assert.AreEqual(80f, Weight(face, "smile"), 1e-3f);
        }

        [Test]
        public void A_control_with_opacity_blends_over_a_tracked_face()
        {
            var face = NewFace("smile");
            NewActuation(false, new[] { face }, Definition(Smile, "smile"));
            var control = NewControl(face, "smile", new[] { 0f, 0.5f });
            StartTracking();
            Submit(Smile, 0.3f);
            Frame();
            Assert.AreEqual(30f, Weight(face, "smile"), 1e-3f);
            Set(control, 1f);
            Frame();
            Assert.AreEqual((30f + 80f) / 2f, Weight(face, "smile"), 1e-3f);
            Submit(Smile, 0.5f);
            Frame();
            Assert.AreEqual((50f + 80f) / 2f, Weight(face, "smile"), 1e-3f);
            Set(control, 0f);
            Frame();
            Assert.AreEqual(50f, Weight(face, "smile"), 1e-3f);
            StopTracking();
            Frame();
            Assert.AreEqual(0f, Weight(face, "smile"), 1e-3f);
        }

        [Test]
        public void A_control_made_after_tracking_started_works_the_same()
        {
            var face = NewFace("smile");
            NewActuation(false, new[] { face }, Definition(Smile, "smile"));
            StartTracking();
            Submit(Smile, 0.3f);
            Frame();
            var control = NewControl(face, "smile", null);
            Set(control, 1f);
            Frame();
            Assert.AreEqual(30f, Weight(face, "smile"), 1e-3f);
            StopTracking();
            Frame();
            Assert.AreEqual(80f, Weight(face, "smile"), 1e-3f);
        }

        [Test]
        public void A_control_added_after_tracking_stopped_does_not_keep_a_blink_that_was_halfway()
        {
            var face = NewFace("lid");
            NewActuation(false, new[] { face }, Definition(Smile, "lid"));
            StartTracking();
            Submit(Smile, 0.3f);
            Frame();
            StopTracking();
            Frame();
            SetWeight(face, "lid", 55f);
            NewControl(face, "lid", new[] { 0f, 0.5f });
            Assert.AreEqual(55f, Weight(face, "lid"));
            StartTracking();
            Frame();
            Assert.AreEqual(0f, Weight(face, "lid"));
        }

        [Test]
        public void Tracking_can_start_while_a_renderer_has_no_mesh()
        {
            var face = NewFace("jaw");
            var other = NewFace("jaw");
            NewActuation(false, new[] { face, other }, Definition(Jaw, "jaw"));
            var mesh = face.sharedMesh;
            face.sharedMesh = null;
            using (new NoWarnings())
            {
                StartTracking();
                Frame();
                StopTracking();
                Frame();
                face.sharedMesh = mesh;
                StartTracking();
                Submit(Jaw, 0.5f);
                Frame();
            }
            Assert.AreEqual((50f, 50f), (Weight(face, "jaw"), Weight(other, "jaw")));
        }

        [Test]
        public void Moving_a_face_does_not_allocate([Values] bool isShared)
        {
            var names = Enumerable.Range(0, 60).Select(i => $"shape{i}").ToArray();
            var face = NewFace(names);
            NewActuation(false, new[] { face }, names.Select(name => Definition("FT/v2/" + name, name)).ToArray());
            if (isShared) foreach (var name in names) NewControl(face, name, null);
            StartTracking();
            var ids = names.Select(name => HVRAddress.AddressToId("FT/v2/" + name)).ToArray();
            var frame = 0;
            void Move()
            {
                frame++;
                for (var i = 0; i < ids.Length; i++) _store.Submit(ids[i], (frame * 7 + i) % 100 / 100f);
                HVRCommsUpdateDriver.SimulateAll();
            }
            for (var i = 0; i < 10; i++) Move();
            Assert.That(Move, Is.Not.AllocatingGCMemory());
            Assert.AreEqual(frame * 7 % 100, Weight(face, "shape0"), 1e-3f);
        }

        // ---------- the component that users add ----------

        [Test]
        public void Automatic_face_tracking_moves_the_face()
        {
            var face = NewFace("jaw", "smile");
            SetWeight(face, "smile", 30f);
            _store = new HVRVariableStore();
            NewComms(_avatar, _store);
            var file = ScriptableObject.CreateInstance<BlendshapeActuationDefinitionFile>();
            _toDestroy.Add(file);
            file.definitions = new[] { Definition(Jaw, "jaw"), Definition(Smile, "smile") };
            var holder = new GameObject("Face tracking");
            holder.transform.SetParent(_avatar.transform);
            var automatic = holder.AddComponent<AutomaticFaceTracking>();
            automatic.useOverrideDefinitionFiles = true;
            automatic.overrideDefinitionFiles = new[] { file };
            _avatar.SetActive(true);
            automatic.OnHVRAvatarReady(false);
            Assert.IsTrue(automatic.successful);
            _relay = automatic.faceTrackingActivityRelay;
            automatic.blendshapeActuation.enabled = true; // Whatever the settings are on this computer.

            Frame();
            Assert.AreEqual((0f, 30f), (Weight(face, "jaw"), Weight(face, "smile")));
            StartTracking();
            Submit(Jaw, 0.4f);
            Frame();
            Assert.AreEqual((40f, 30f), (Weight(face, "jaw"), Weight(face, "smile")));
            StopTracking();
            Frame();
            Assert.AreEqual((0f, 0f), (Weight(face, "jaw"), Weight(face, "smile")));
        }

        // ---------- many random faces, against a model of the rules ----------

        [Test]
        public void Random_faces_follow_the_rules([Values(1, 2, 3, 4, 5, 6)] int seed, [Values] bool isWearer, [Values] bool someAreShared)
        {
            var random = new System.Random(seed);
            const int shapeCount = 40;
            var names = Enumerable.Range(0, shapeCount).Select(i => $"shape{i}").ToArray();
            // Not the same order on every mesh.
            var faces = Enumerable.Range(0, 3).Select(_ => NewFace(names.OrderBy(_ => random.Next()).Take(20 + random.Next(20)).ToArray())).ToArray();
            var definitions = new List<BlendshapeActuationDefinition>();
            for (var i = 0; i < 50; i++)
            {
                var inverted = random.Next(3) == 0;
                definitions.Add(Definition($"FT/v2/Random{random.Next(30)}", inverted ? 0.75f : 0f, inverted ? 0f : random.Next(3) == 0 ? -1f : 1f,
                    0f, random.Next(4) == 0 ? 0.5f : 1f, Enumerable.Range(0, 1 + random.Next(3)).Select(_ => names[random.Next(shapeCount)]).ToArray()));
            }
            var addresses = definitions.Select(d => d.address).Distinct().ToArray();
            var ownersOfShape = names.ToDictionary(name => name, name => definitions.Count(d => d.blendshapes.Contains(name)));

            // Weight on the renderer, and last weight that face tracking wrote (NaN: none).
            var weights = new Dictionary<(SkinnedMeshRenderer, string), (float now, float last)>();
            foreach (var face in faces)
            {
                foreach (var name in Names(face))
                {
                    var authored = random.Next(4) == 0 ? random.Next(100) : 0f;
                    SetWeight(face, name, authored);
                    weights[(face, name)] = (authored, float.NaN);
                }
            }
            NewActuation(isWearer, faces, definitions.ToArray());

            var shared = new HashSet<(SkinnedMeshRenderer, string)>();
            var tracking = false;
            for (var frame = 0; frame < 300; frame++)
            {
                if (random.Next(tracking ? 40 : 8) == 0)
                {
                    tracking = !tracking;
                    if (tracking) StartTracking();
                    else
                    {
                        StopTracking();
                        foreach (var key in weights.Keys.ToArray()) if (ownersOfShape[key.Item2] > 0) weights[key] = (0f, float.NaN);
                    }
                }
                foreach (var address in addresses)
                {
                    if (random.Next(3) != 0) continue;
                    var value = random.Next(4) == 0 ? random.Next(3) - 1 : (float)(random.NextDouble() * 2.4 - 1.2);
                    Submit(address, value);
                    if (!tracking) continue;
                    foreach (var definition in definitions.Where(d => d.address == address))
                    {
                        var weight = Mathf.Clamp01(Mathf.Lerp(definition.outStart, definition.outEnd, Mathf.InverseLerp(definition.inStart, definition.inEnd, value))) * 100f;
                        foreach (var face in faces)
                        {
                            foreach (var name in definition.blendshapes)
                            {
                                if (weights.TryGetValue((face, name), out var state) && state.last != weight) weights[(face, name)] = (weight, weight);
                            }
                        }
                    }
                }
                Frame();
                foreach (var pair in weights) Assert.AreEqual(pair.Value.now, Weight(pair.Key.Item1, pair.Key.Item2), 1e-3f, $"frame {frame}, {pair.Key.Item2}, tracking {tracking}");

                // Something else moves a few blendshapes, such as a blink. Not the ones with several definitions: within a frame, only the
                // last one counts, so whether the blendshape was taken back depends on the values in between.
                foreach (var key in weights.Keys.ToArray())
                {
                    if (random.Next(20) != 0) continue;
                    var other = random.Next(100);
                    if (ownersOfShape[key.Item2] > 1) continue;
                    SetWeight(key.Item1, key.Item2, other);
                    weights[key] = (other, weights[key].last);
                }

                // Something gets a layer on a blendshape, with nothing to show yet: this must not change anything.
                if (!someAreShared || random.Next(10) != 0) continue;
                var (renderer, shape) = weights.Keys.ElementAt(random.Next(weights.Count));
                if (weights[(renderer, shape)].now != 0f || !shared.Add((renderer, shape))) continue;
                var layered = BasisLayeredControl.GetOrCreate(_actuation);
                layered.Register(renderer, new[] { new ControlledAccessor { type = ControlledAccessorType.BlendShape, name = shape } }, 5);
                BlendshapeActuation.OnLayersRegistered(layered);
                // If it had a value, it is shown again.
                var last = weights[(renderer, shape)].last;
                if (tracking && !float.IsNaN(last)) weights[(renderer, shape)] = (last, last);
            }
            if (someAreShared) Assert.Greater(shared.Count, 5);
            if (!someAreShared) Assert.IsFalse(_avatar.TryGetComponent<BasisLayeredControl>(out _));
        }

        // ---------- helpers ----------

        private static BlendshapeActuationDefinition Definition(string address, params string[] blendshapes) => Definition(address, 0f, 1f, 0f, 1f, blendshapes);

        private static BlendshapeActuationDefinition Definition(string address, float inStart, float inEnd, float outStart, float outEnd, params string[] blendshapes) => new()
        {
            address = address, inStart = inStart, inEnd = inEnd, outStart = outStart, outEnd = outEnd, blendshapes = blendshapes
        };

        /// The avatar is made with its first renderer.
        private SkinnedMeshRenderer NewFace(params string[] blendshapes)
        {
            if (_avatar == null)
            {
                _avatar = new GameObject("Avatar");
                _toDestroy.Add(_avatar);
                _avatar.SetActive(false);
                _avatar.AddComponent<BasisAvatar>().IsOwnedLocally = true; // Otherwise, Vixxy looks for the remote player wearing it.
            }
            var renderer = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
            renderer.transform.SetParent(_avatar.transform);
            renderer.sharedMesh = NewMesh(blendshapes);
            return renderer;
        }

        private Mesh NewMesh(params string[] blendshapes)
        {
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
            foreach (var blendshape in blendshapes) mesh.AddBlendShapeFrame(blendshape, 100f, new[] { Vector3.one, Vector3.one, Vector3.one }, null, null);
            _toDestroy.Add(mesh);
            return mesh;
        }

        private void NewActuation(bool isWearer, SkinnedMeshRenderer[] renderers, params BlendshapeActuationDefinition[] definitions) => NewActuation(isWearer, renderers, null, definitions);

        private void NewActuation(bool isWearer, SkinnedMeshRenderer[] renderers, AddressOverride[] overrides, params BlendshapeActuationDefinition[] definitions) => NewActuation(isWearer, renderers, overrides, false, definitions);

        /// What AutomaticFaceTracking does when the avatar is ready.
        private void NewActuation(bool isWearer, SkinnedMeshRenderer[] renderers, AddressOverride[] overrides, bool alreadyTracking, params BlendshapeActuationDefinition[] definitions)
        {
            _isWearer = isWearer;
            _store = isWearer ? AcquisitionService.SceneInstance.VariableStore : new HVRVariableStore();
            var comms = NewComms(_avatar, _store);
            _avatar.SetActive(true);

            _relay = FaceTrackingActivityRelay.GetOrCreate(_avatar.GetComponent<BasisAvatar>());
            _relay.OnHVRAvatarReady(isWearer);
            if (alreadyTracking) StartTracking();

            var file = ScriptableObject.CreateInstance<BlendshapeActuationDefinitionFile>();
            _toDestroy.Add(file);
            file.definitions = definitions;
            file.addressOverrides = overrides ?? Array.Empty<AddressOverride>();

            var holder = new GameObject("Generated__BlendshapeActuation");
            holder.SetActive(false);
            holder.transform.SetParent(_avatar.transform);
            _actuation = holder.AddComponent<BlendshapeActuation>();
            _actuation.AutoDefine(new[] { file }, renderers.ToList());
            holder.SetActive(true);
            _actuation.OnHVRAvatarReady(isWearer);
        }

        private static HVRAvatarComms NewComms(GameObject avatar, HVRVariableStore store)
        {
            var comms = avatar.AddComponent<HVRAvatarComms>();
            typeof(HVRAvatarComms).GetField("isFromPrefab", Private).SetValue(comms, true);
            typeof(HVRAvatarComms).GetProperty(nameof(HVRAvatarComms.VariableStore)).SetValue(comms, store);
            return comms;
        }

        /// A control which moves a blendshape between 0 and 80.
        private HVRVixxyControl NewControl(SkinnedMeshRenderer renderer, string blendshape, float[] opacities)
        {
            var holder = new GameObject("Control");
            holder.SetActive(false);
            holder.transform.SetParent(_avatar.transform);
            var control = holder.AddComponent<HVRVixxyControl>();
            control.networked = false;
            var property = new HVRVixxyPropertyFloat
            {
                fullClassName = typeof(SkinnedMeshRenderer).FullName, variant = HVRVixxyPropertyVariant.BlendShape, propertyName = blendshape,
                choices = new[] { 0f, 80f }
            };
            if (opacities != null) property.opacities = opacities;
            control.subjects = new[]
            {
                new HVRVixxySubject
                {
                    selection = HVRVixxySelection.Normal, targets = new[] { renderer.gameObject }, childrenOf = Array.Empty<GameObject>(),
                    exceptions = Array.Empty<GameObject>(), properties = new List<HVRVixxyPropertyBase> { property }
                }
            };
            holder.SetActive(true);
            control.OnHVRAvatarReady(_isWearer);
            Frame();
            return control;
        }

        private static void Set(HVRVixxyControl control, float value) => control.orchestrator.VariableStore.Submit(control.AddressId, value);

        private void Submit(string address, float value) => _store.Submit(HVRAddress.AddressToId(address), value);

        /// The tracking of the wearer starts with a sample, and the one of the others with a value from the network.
        private void StartTracking()
        {
            if (_isWearer) Sample();
            else _store.Submit(FaceTrackingActivityRelay.ActivityAddressId, 1f);
            Assert.IsTrue(_relay.IsTrackingActive);
        }

        /// The scene has the avatar of the player too, which shares the variable store of the wearer: it would stop the tracking.
        private static void Sample()
        {
            foreach (var relay in Object.FindObjectsByType<FaceTrackingActivityRelay>()) relay.NotifySourceSample(HVRAddress.AddressToId("FT/v2/TestSample"));
        }

        private void StopTracking() => _store.Submit(FaceTrackingActivityRelay.ActivityAddressId, 0f);

        private void Frame()
        {
            // The tracking of the wearer stops by itself half a second after the last sample.
            if (_isWearer && _relay.IsTrackingActive) Sample();
            HVRCommsUpdateDriver.SimulateAll();
        }

        private static IEnumerable<string> Names(SkinnedMeshRenderer renderer) => Enumerable.Range(0, renderer.sharedMesh.blendShapeCount).Select(i => renderer.sharedMesh.GetBlendShapeName(i));
        private static float Weight(SkinnedMeshRenderer renderer, string name) => renderer.GetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex(name));
        private static void SetWeight(SkinnedMeshRenderer renderer, string name, float weight) => renderer.SetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex(name), weight);

        /// Fails if anything is logged, as BasisDebug logs warnings as plain messages.
        private sealed class NoWarnings : IDisposable
        {
            private readonly List<string> _messages = new();
            public NoWarnings() => Application.logMessageReceived += Collect;
            private void Collect(string message, string stackTrace, LogType type) => _messages.Add(message);

            public void Dispose()
            {
                Application.logMessageReceived -= Collect;
                Assert.IsEmpty(_messages);
            }
        }
    }
}
