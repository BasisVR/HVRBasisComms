using System;
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using Basis.Scripts.LayeredControl;
using HVR.Vixxy;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// Paths in general, whether controls may use them or not.
    public class VixxyPropertyPathTests
    {
        [Serializable]
        public struct Inner
        {
            public float number;
            public Vector3 vector;
            public string[] texts;
        }

        [Serializable]
        public class Outer
        {
            public Inner inner;
            public List<Inner> list = new() { new Inner(), new Inner() };
        }

        public class Base : MonoBehaviour
        {
            [SerializeField] private float hidden = 1f;
            public float Hidden => hidden;
        }

        public class Target : Base
        {
            public float number;
            public bool flag;
            public Outer outer = new();
            public Inner[] array = { new Inner { texts = new[] { "a", "b" } } };
            public Outer missing;
            public readonly float fixedNumber = 1f;
            public float[,] grid = new float[1, 1];
            public float Property { get; set; }
            public float ReadOnlyProperty => 1f;
            public Vector3 ReadOnlyVector => Vector3.one;
            public Outer ReadOnlyOuter => outer;
        }

        private GameObject _go;
        private Target _target;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("Target");
            _target = _go.AddComponent<Target>();
            _target.missing = null;
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_go);

        private static HVRVixxyPropertyPath Resolve(Type type, string text)
        {
            Assert.AreEqual(HVRVixxyPropertyBakeResult.Success, HVRVixxyPropertyPath.Resolve(type, text, out var path), text);
            return path;
        }

        private static string Describe(HVRVixxyPropertyPath path) => string.Join(" ", path.Steps.Select(step => step.type == ControlledAccessorType.Index ? $"{step.index}" : $"{step.type}:{step.name}"));

        [TestCase("number", "Field:number", "number", typeof(float))]
        [TestCase("hidden", "Field:hidden", "hidden", typeof(float))]
        [TestCase("Property", "Property:Property", "Property", typeof(float))]
        [TestCase("outer.inner.vector.x", "Field:outer Field:inner Field:vector Field:x", "outer.inner.vector.x", typeof(float))]
        [TestCase("outer.list.Array.data[1].number", "Field:outer Field:list 1 Field:number", "outer.list[].number", typeof(float))]
        [TestCase("array.Array.data[0].texts.Array.data[12]", "Field:array 0 Field:texts 12", "array[].texts[]", typeof(string))]
        [TestCase("ReadOnlyOuter.inner.number", "Property:ReadOnlyOuter Field:inner Field:number", "ReadOnlyOuter.inner.number", typeof(float))]
        public void Resolve_FollowsAnyPath(string text, string steps, string pattern, Type valueType)
        {
            var path = Resolve(typeof(Target), text);
            Assert.AreEqual((steps, pattern, valueType), (Describe(path), path.Pattern, path.ValueType));
        }

        [Test]
        public void Resolve_UsesTheNamesOfTheMembers()
        {
            Assert.AreEqual("Property:materials 2", Describe(Resolve(typeof(SkinnedMeshRenderer), "m_Materials.Array.data[2]")));
            Assert.AreEqual("Field:sources 1 Field:weight", Describe(Resolve(typeof(BasisParentConstraint), "m_Sources.Array.data[1].weight")));
            Assert.AreEqual("Field:sources 1 Field:weight", Describe(Resolve(typeof(BasisParentConstraint), "sources.Array.data[1].weight")));
            Assert.AreEqual("Field:weight", Describe(Resolve(typeof(BasisParentConstraint), "m_Weight")));
            Assert.AreEqual("m_Materials.Array.data[2]", HVRVixxyPropertyPath.ItemOf("m_Materials", 2));
        }

        [TestCase(null, nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase(".number", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("outer..inner", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("array[0]", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("Array.data[0]", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("array.Array.data[-1]", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("array.Array.data[ 1]", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("array.Array.data[0", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("array.Array.data[99999999999]", nameof(HVRVixxyPropertyBakeResult.PathIsNotParseable))]
        [TestCase("nothing", nameof(HVRVixxyPropertyBakeResult.PathDoesNotExist))]
        [TestCase("outer.nothing", nameof(HVRVixxyPropertyBakeResult.PathDoesNotExist))]
        [TestCase("m_Weight", nameof(HVRVixxyPropertyBakeResult.PathDoesNotExist))]
        [TestCase("number.Array.data[0]", nameof(HVRVixxyPropertyBakeResult.PathDoesNotExist))]
        [TestCase("grid.Array.data[0]", nameof(HVRVixxyPropertyBakeResult.PathDoesNotExist))]
        [TestCase("array.Array.size", nameof(HVRVixxyPropertyBakeResult.PathDoesNotExist))]
        [TestCase("fixedNumber", nameof(HVRVixxyPropertyBakeResult.PathCannotBeWritten))]
        [TestCase("ReadOnlyProperty", nameof(HVRVixxyPropertyBakeResult.PathCannotBeWritten))]
        [TestCase("ReadOnlyVector.x", nameof(HVRVixxyPropertyBakeResult.PathCannotBeWritten))]
        public void Resolve_SaysWhatIsWrong(string text, string expected)
        {
            Assert.AreEqual(expected, HVRVixxyPropertyPath.Resolve(typeof(Target), text, out var path).ToString());
            Assert.IsNull(path);
        }

        [Test]
        public void TryRead_GivesTheValue_UnlessTheComponentDoesNotHaveIt()
        {
            object Read(string text) => Resolve(typeof(Target), text).TryRead(_target, out var value) ? value : "none";
            _target.outer.list[1] = new Inner { vector = new Vector3(1f, 2f, 3f) };
            Assert.AreEqual(2f, Read("outer.list.Array.data[1].vector.y"));
            Assert.AreEqual("b", Read("array.Array.data[0].texts.Array.data[1]"));
            Assert.AreEqual(1f, Read("hidden"));
            Assert.AreEqual("none", Read("outer.list.Array.data[2].vector.y"));
            Assert.AreEqual("none", Read("outer.list.Array.data[0].texts.Array.data[0]"), "this list is null");
            Assert.AreEqual("none", Read("missing.inner.number"));
        }

        [Test]
        public void TryRead_DoesNotCreateInstancesOfTheMaterials()
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var renderer = _go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { material };
            Assert.IsTrue(Resolve(typeof(MeshRenderer), "m_Materials.Array.data[0]").TryRead(renderer, out var value));
            Assert.AreSame(material, value);
            Assert.AreSame(material, renderer.sharedMaterial);
            Object.DestroyImmediate(material);
        }

        /// The steps are the ones that BasisLayeredControl understands, for every kind of path.
        [TestCase("number")]
        [TestCase("hidden")]
        [TestCase("Property")]
        [TestCase("outer.inner.vector.x")]
        [TestCase("outer.list.Array.data[1].number")]
        [TestCase("array.Array.data[0].vector.z")]
        public void Layers_ChangeWhatThePathDescribes(string text)
        {
            var path = Resolve(typeof(Target), text);
            Assert.IsTrue(path.TryRead(_target, out var original));
            var layered = _go.AddComponent<BasisLayeredControl>();
            var layer = layered.Register(_target, path.Steps, 0, null, _target);
            layer.SetValue(LayeredValue.Of(7f), 1f);
            BasisLayeredControl.SimulateAll();
            path.TryRead(_target, out var changed);
            Assert.AreEqual(7f, changed);

            layer.Release();
            BasisLayeredControl.SimulateAll();
            path.TryRead(_target, out var after);
            Assert.AreEqual(original, after);
        }

        /// Adding to that list lets every avatar change more things: this test is there to make sure that it is done on purpose.
        [Test]
        public void OnlyMaterialSlots_AndTheWeightsOfConstraints_ArePermitted()
        {
            bool IsPermitted(Type type, string text) => HVR_VixxyPermitted.IsPathPermitted(type, Resolve(type, text));
            Assert.IsTrue(IsPermitted(typeof(MeshRenderer), "m_Materials.Array.data[3]"));
            Assert.IsTrue(IsPermitted(typeof(BasisAimConstraint), "weight"));
            Assert.IsTrue(IsPermitted(typeof(BasisAimConstraint), "sources.Array.data[3].weight"));

            Assert.IsFalse(IsPermitted(typeof(MeshRenderer), "materials"));
            Assert.IsFalse(IsPermitted(typeof(MeshRenderer), "sharedMaterials.Array.data[0]"));
            Assert.IsFalse(IsPermitted(typeof(BasisAimConstraint), "sources"));
            Assert.IsFalse(IsPermitted(typeof(BasisAimConstraint), "sources.Array.data[0]"));
            Assert.IsFalse(IsPermitted(typeof(BasisAimConstraint), "sources.Array.data[0].sourceTransform"));
            Assert.IsFalse(IsPermitted(typeof(BasisAimConstraint), "constraintActive"));
            Assert.IsFalse(IsPermitted(typeof(BasisBlendConstraint), "positionWeight"));
            Assert.IsFalse(IsPermitted(typeof(Transform), "localPosition.x"));
            Assert.IsFalse(IsPermitted(typeof(Target), "number"));
        }
    }
}
