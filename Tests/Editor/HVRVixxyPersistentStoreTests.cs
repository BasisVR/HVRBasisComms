using System;
using NUnit.Framework;

namespace HVR.Basis.Comms.Tests
{
    public class HVRVixxyPersistentStoreTests
    {
        private string _group, _v1, _v2;

        [SetUp]
        public void SetUp()
        {
            // The store is the real one of this machine: use keys nothing else has, and remove them afterwards.
            var run = Guid.NewGuid().ToString("N");
            _group = $"group:test-{run}|Address";
            _v1 = $"avatar:test-{run}-v1|Address";
            _v2 = $"avatar:test-{run}-v2|Address";
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var key in new[] { _group, _v1, _v2 }) HVRVixxyPersistentStore.Set(key, 0f, 0f);
        }

        [Test]
        public void KeysOfAContentGroup()
        {
            Assert.That(HVRVixxyPersistentStore.TryResolveAvatarKeys("url", " ABC ", "Address", out var key, out var legacyKey));
            Assert.That(key, Is.EqualTo("group:abc|Address"));
            Assert.That(legacyKey, Is.EqualTo("avatar:url|Address"));
        }

        [Test]
        public void KeysWithoutAContentGroup()
        {
            Assert.That(HVRVixxyPersistentStore.TryResolveAvatarKeys("url", "", "Address", out var key, out var legacyKey));
            Assert.That(key, Is.EqualTo("avatar:url|Address"));
            Assert.That(legacyKey, Is.Null);
            Assert.That(HVRVixxyPersistentStore.TryResolveAvatarKeys(null, null, "Address", out _, out _), Is.False);
        }

        [Test]
        public void ExistingSaveIsCarriedOverToTheGroup()
        {
            HVRVixxyPersistentStore.Set(_v1, 1f, 0f);

            Assert.That(HVRVixxyPersistentStore.TryRestore(_group, _v1, out var value));
            Assert.That(value, Is.EqualTo(1f));
            Assert.That(HVRVixxyPersistentStore.TryRestore(_group, _v2, out value));
            Assert.That(value, Is.EqualTo(1f));
        }

        [Test]
        public void ReturningToTheDefaultIsNotUndoneByTheSaveOfAnotherUpload()
        {
            HVRVixxyPersistentStore.Set(_v1, 1f, 0f);

            HVRVixxyPersistentStore.Save(_group, _v2, 0f, 0f);

            Assert.That(HVRVixxyPersistentStore.TryRestore(_group, _v1, out var value));
            Assert.That(value, Is.EqualTo(0f));
        }

        [Test]
        public void WithoutAGroupTheDefaultIsNotStored()
        {
            HVRVixxyPersistentStore.Save(_v1, null, 1f, 0f);
            HVRVixxyPersistentStore.Save(_v1, null, 0f, 0f);

            Assert.That(HVRVixxyPersistentStore.TryGet(_v1, out _), Is.False);
        }
    }
}
