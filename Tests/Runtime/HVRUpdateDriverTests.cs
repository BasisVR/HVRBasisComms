using System;
using System.Collections.Generic;
using System.Reflection;
using HVR.Basis.Comms;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// Per-frame work driven by HVRCommsUpdateDriver, and the rules it has to follow: no allocation every frame.
    public class HVRUpdateDriverTests
    {
        private readonly List<Object> _toDestroy = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _toDestroy) if (o != null) Object.DestroyImmediate(o);
            _toDestroy.Clear();
        }

        [Test]
        public void Reading_enabled_through_the_reflected_getter_does_not_box()
        {
            var source = New("Source").AddComponent<AudioSource>();
            var factory = typeof(HVRComponentCondition).GetMethod("EnabledGetterOf", BindingFlags.NonPublic | BindingFlags.Static);
            var getter = (Func<Component, bool>)factory.Invoke(null, new object[] { typeof(AudioSource) });

            Assert.IsTrue(getter(source));
            source.enabled = false;
            Assert.IsFalse(getter(source));
            Assert.That(() => { getter(source); }, Is.Not.AllocatingGCMemory());
        }

        private GameObject New(string name)
        {
            var go = new GameObject(name);
            _toDestroy.Add(go);
            return go;
        }
    }
}
