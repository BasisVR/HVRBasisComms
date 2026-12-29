using System.Collections.Generic;
using Basis.Scripts.BasisSdk;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.Comms.Tests
{
    /// What HVRMeasure measures, and the values it sends.
    public class HVRMeasureTests
    {
        private readonly List<GameObject> _toDestroy = new();
        private GameObject _avatar;
        private HVRVariableStore _store;
        private Transform _source, _target;
        private HVRMeasure _measure;

        [SetUp]
        public void SetUp()
        {
            _avatar = New("Avatar", null);
            _avatar.SetActive(false);
            _avatar.AddComponent<BasisAvatar>();
            var comms = _avatar.AddComponent<HVRAvatarComms>();
            _store = new HVRVariableStore();
            typeof(HVRAvatarComms).GetProperty(nameof(HVRAvatarComms.VariableStore)).SetValue(comms, _store);
            _source = New("Source", _avatar.transform).transform;
            _target = New("Target", _avatar.transform).transform;
            _measure = New("Measure", _avatar.transform).AddComponent<HVRMeasure>();
            _measure.source = _source;
            _measure.target = _target;
            _measure.remapFrom = _measure.remapTo = new Vector2(0f, 1000f); // As measured
            _measure.valueAddress = Output("Value");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _toDestroy) if (go != null) Object.DestroyImmediate(go);
            _toDestroy.Clear();
        }

        [Test]
        public void Distance()
        {
            _measure.measurementType = HVRMeasureType.Distance;
            _target.position = new Vector3(3f, 4f, 0f);
            Assert.AreEqual(5f, Measured("Value"), 1e-4f);
        }

        [Test]
        public void Distance_InTheSpaceOfTheAvatar_DoesNotChangeWithItsScale()
        {
            _measure.measurementType = HVRMeasureType.Distance;
            _measure.space = HVRMeasureSpace.ContextSpace;
            _target.localPosition = new Vector3(3f, 4f, 0f);
            _avatar.transform.localScale = Vector3.one * 2f;
            Assert.AreEqual(5f, Measured("Value"), 1e-3f);
        }

        // ---------- custom space ----------

        [Test]
        public void Distance_InACustomSpace()
        {
            _measure.measurementType = HVRMeasureType.Distance;
            UseCustomSpaceTwiceAsLarge();
            _target.position = Vector3.right * 4f;
            Assert.AreEqual(2f, Measured("Value"), 1e-4f);
        }

        [Test]
        public void Raycast_InACustomSpace()
        {
            _measure.measurementType = HVRMeasureType.Raycast;
            _measure.target = null;
            _measure.raycastDirection = Vector3.forward;
            _measure.raycastMaximumDistance = 10f;
            UseCustomSpaceTwiceAsLarge();
            _source.position = Vector3.up * 500f; // Away from anything else
            var wall = New("Wall", null);
            wall.transform.position = new Vector3(0f, 500f, 4.5f);
            wall.AddComponent<BoxCollider>();
            Physics.SyncTransforms();
            Assert.AreEqual(2f, Measured("Value"), 1e-3f);
        }

        [TestCase(HVRMeasureType.Distance, true)]
        [TestCase(HVRMeasureType.Speed, true)]
        [TestCase(HVRMeasureType.Raycast, true)]
        [TestCase(HVRMeasureType.Angle, false)]
        [TestCase(HVRMeasureType.RotationDifference, false)]
        public void TheCustomSpace_IsOnlyKeptWhereItMatters(HVRMeasureType type, bool kept)
        {
            _measure.measurementType = type;
            UseCustomSpaceTwiceAsLarge();
            _measure.PruneUnusedReferences();
            Assert.AreEqual(kept, _measure.spaceReference != null);
        }

        private void UseCustomSpaceTwiceAsLarge()
        {
            var space = New("Space", _avatar.transform).transform;
            space.localScale = Vector3.one * 2f;
            _measure.space = HVRMeasureSpace.Custom;
            _measure.spaceReference = space;
        }

        [Test]
        public void Angle_BetweenTwoTargets()
        {
            _measure.measurementType = HVRMeasureType.Angle;
            var second = New("Second target", _avatar.transform).transform;
            _measure.target2 = second;
            _target.position = Vector3.right;
            second.position = Vector3.up * 3f;
            Assert.AreEqual(90f, Measured("Value"), 1e-2f);
        }

        [TestCase(HVRMeasureAngleKind.IncludeRoll, 90f)]
        [TestCase(HVRMeasureAngleKind.DoNotIncludeRoll, 0f)]
        public void RotationDifference_OfARoll(HVRMeasureAngleKind kind, float expected)
        {
            _measure.measurementType = HVRMeasureType.RotationDifference;
            _measure.angleMeasurement = kind;
            _target.rotation = Quaternion.Euler(0f, 0f, 90f);
            Assert.AreEqual(expected, Measured("Value"), 0.1f);
        }

        [Test]
        public void TheRange_IsConverted_AndClamped()
        {
            _measure.measurementType = HVRMeasureType.Distance;
            _measure.remapFrom = new Vector2(1f, 3f);
            _measure.remapTo = new Vector2(1f, 0f); // Reversed: 1 when close
            _target.position = Vector3.right * 2f;
            Assert.AreEqual(0.5f, Measured("Value"), 1e-4f);
            _target.position = Vector3.right * 10f;
            Assert.AreEqual(0f, Measured("Value"), 1e-4f);
            _target.position = Vector3.zero;
            Assert.AreEqual(1f, Measured("Value"), 1e-4f);
        }

        [Test]
        public void AValueWhichDoesNotChange_IsNotSentAgain()
        {
            _measure.measurementType = HVRMeasureType.Distance;
            _target.position = Vector3.right;
            Measured("Value");
            var sent = 0;
            _store.RegisterAddresses(new[] { HVRAddress.AddressToId(Address("Value")) }, (_, _) => sent++);
            HVRCommsUpdateDriver.SimulateMeasures();
            Assert.AreEqual(0, sent);
            _target.position = Vector3.right * 2f;
            HVRCommsUpdateDriver.SimulateMeasures();
            Assert.AreEqual(1, sent);
        }

        private static string Address(string name) => $"HVRMeasureTests/{name}";

        private HVRAddressSelectorToggle Output(string name)
        {
            // The store only keeps the values of addresses it knows.
            _store.SubmitOrDefineDefaultValue(HVRAddress.AddressToId(Address(name)), 0f);
            return new HVRAddressSelectorToggle { isActive = true, address = new HVRAddressSelector { path = Address(name) } };
        }

        private float Measured(string name)
        {
            _avatar.SetActive(true);
            HVRCommsUpdateDriver.SimulateMeasures();
            return _store.GetValue(HVRAddress.AddressToId(Address(name)));
        }

        private GameObject New(string name, Transform parent)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            _toDestroy.Add(go);
            return go;
        }
    }
}
