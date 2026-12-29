using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HVR.Basis.Comms;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.BasisSdk.Players;
using HVR.Vixxy;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// A menu item saves the value the user picks, and gives it back when an avatar loads: which controls share a saved value.
    public class VixxyMenuItemTests
    {
        private readonly List<GameObject> _avatars = new();
        private readonly List<string> _keys = new();
        private string _run;
        private string _previousAvatarId;

        [SetUp]
        public void SetUp()
        {
            _run = Guid.NewGuid().ToString("N"); // The store is the real one of this machine
            _previousAvatarId = BasisLocalPlayer.CurrentAvatarUniqueID;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var key in _keys) HVRVixxyPersistentStore.Set(key, 0f, 0f);
            _keys.Clear();
            foreach (var avatar in _avatars) if (avatar != null) Object.DestroyImmediate(avatar);
            _avatars.Clear();
            BasisLocalPlayer.CurrentAvatarUniqueID = _previousAvatarId;
        }

        [Test]
        public void Tag_RemembersEachAddressSeparately()
        {
            var tag = Tag("Outfit");
            var worn = NewAvatar();
            worn.Item("Hat", HVRVixxyRememberScope.RememberInThisTag, tag).ApplyValue(0.25f);
            worn.Item("Coat", HVRVixxyRememberScope.RememberInThisTag, tag).ApplyValue(0.75f);

            var next = NewAvatar();
            Assert.AreEqual(0.25f, Restored(next.Item("Hat", HVRVixxyRememberScope.RememberInThisTag, tag)));
            Assert.AreEqual(0.75f, Restored(next.Item("Coat", HVRVixxyRememberScope.RememberInThisTag, tag)));
            Assert.AreEqual(0f, Restored(next.Item("Shoes", HVRVixxyRememberScope.RememberInThisTag, tag)), "never changed");
        }

        [Test]
        public void Tag_IsNotSharedWithAnotherTag_OrWithNoTag()
        {
            var worn = NewAvatar();
            worn.Item("Hat", HVRVixxyRememberScope.RememberInThisTag, Tag("Outfit")).ApplyValue(1f);

            var next = NewAvatar();
            Assert.AreEqual(0f, Restored(next.Item("Hat", HVRVixxyRememberScope.RememberInThisTag, Tag("Other"))));
            Assert.AreEqual(0f, Restored(next.Item("Hat", HVRVixxyRememberScope.RememberInThisTag, "")));
            Assert.AreEqual(0f, Restored(next.Item("Hat", HVRVixxyRememberScope.RememberAcrossAvatars, "")));
        }

        [Test]
        public void Tag_BackToTheDefault_IsForgotten()
        {
            var tag = Tag("Outfit");
            var worn = NewAvatar().Item("Hat", HVRVixxyRememberScope.RememberInThisTag, tag);
            worn.ApplyValue(1f);
            worn.ApplyValue(0f);
            Assert.IsFalse(HVRVixxyPersistentStore.TryGet($"tag:{tag}|{Address("Hat")}", out _));
        }

        [Test]
        public void AcrossAvatars_IsSharedByEveryAvatar()
        {
            NewAvatar().Item("Hat", HVRVixxyRememberScope.RememberAcrossAvatars, "").ApplyValue(0.5f);
            Assert.AreEqual(0.5f, Restored(NewAvatar().Item("Hat", HVRVixxyRememberScope.RememberAcrossAvatars, "")));
        }

        [Test]
        public void ThisAvatar_IsSharedByTheUploadsOfAContentGroup()
        {
            var group = $"test-{_run}";
            foreach (var name in new[] { group, $"other-{_run}" }) _keys.Add($"group:{name}|{Address("Hat")}");
            for (var upload = 0; upload < 3; upload++) _keys.Add($"avatar:{UploadId(upload)}|{Address("Hat")}");
            NewAvatar(group).Item("Hat", HVRVixxyRememberScope.RememberInThisAvatar, "").ApplyValue(0.5f);

            Assert.AreEqual(0.5f, Restored(NewAvatar(group).Item("Hat", HVRVixxyRememberScope.RememberInThisAvatar, "")));
            Assert.AreEqual(0f, Restored(NewAvatar($"other-{_run}").Item("Hat", HVRVixxyRememberScope.RememberInThisAvatar, "")));
        }

        [Test]
        public void DoNotRemember_AlwaysStartsAtTheDefault()
        {
            NewAvatar().Item("Hat", HVRVixxyRememberScope.DoNotRemember, "").ApplyValue(1f);
            Assert.AreEqual(0f, Restored(NewAvatar().Item("Hat", HVRVixxyRememberScope.DoNotRemember, "")));
        }

        [Test]
        public void ARestoredValue_ReachesTheVariablesOfTheAvatar()
        {
            NewAvatar().Item("Hat", HVRVixxyRememberScope.RememberAcrossAvatars, "").ApplyValue(0.5f);
            var next = NewAvatar();
            Restored(next.Item("Hat", HVRVixxyRememberScope.RememberAcrossAvatars, ""));
            Assert.AreEqual(0.5f, next.Store.GetValue(HVRAddress.AddressToId(Address("Hat"))));
        }

        [Test]
        public void AnotherPersonsAvatar_IsNotGivenOurSavedValues()
        {
            NewAvatar().Item("Hat", HVRVixxyRememberScope.RememberAcrossAvatars, "").ApplyValue(0.5f);
            var remote = NewAvatar();
            var item = remote.Item("Hat", HVRVixxyRememberScope.RememberAcrossAvatars, "", false);
            Assert.AreEqual(0f, item.GetValue());
            Assert.AreEqual(0f, remote.Store.GetValue(HVRAddress.AddressToId(Address("Hat"))));
        }

        [Test]
        public void SavedValues_SurviveARestart()
        {
            var key = $"global:{Address("Restart")}";
            HVRVixxyPersistentStore.Set(key, 0.1f, 0f);
            HVRVixxyPersistentStore.FlushNow();
            // As after a restart: nothing is in memory, so the next read comes from the file.
            typeof(HVRVixxyPersistentStore).GetField("_values", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);

            Assert.IsTrue(HVRVixxyPersistentStore.TryGet(key, out var value));
            Assert.AreEqual(0.1f, value);
        }

        // ---------- helpers ----------

        private string Tag(string name) => $"test-{_run}-{name}";

        private string Address(string name)
        {
            var address = $"VixxyMenuItemTests/{_run}/{name}";
            var key = $"global:{address}";
            if (!_keys.Contains(key)) _keys.Add(key);
            foreach (var tag in new[] { "Outfit", "Other" })
            {
                var tagKey = $"tag:{Tag(tag)}|{address}";
                if (!_keys.Contains(tagKey)) _keys.Add(tagKey);
            }
            return address;
        }

        private string UploadId(int index) => $"test-{_run}-upload-{index}";

        /// Each one is a different upload, worn from then on. It is inactive, so that no component of it runs by itself.
        private Avatar NewAvatar(string contentGroup = null)
        {
            BasisLocalPlayer.CurrentAvatarUniqueID = UploadId(_avatars.Count);
            var root = new GameObject("Avatar");
            _avatars.Add(root);
            root.SetActive(false);
            var avatar = root.AddComponent<BasisAvatar>();
            avatar.BasisBundleDescription = new BasisBundleDescription { ContentGroupId = contentGroup };
            var comms = root.AddComponent<HVRAvatarComms>();
            var store = new HVRVariableStore();
            typeof(HVRAvatarComms).GetProperty(nameof(HVRAvatarComms.VariableStore)).SetValue(comms, store);
            return new Avatar { Test = this, Root = root, Store = store };
        }

        private class Avatar
        {
            public VixxyMenuItemTests Test;
            public GameObject Root;
            public HVRVariableStore Store;

            public HVRVixxyMenuItem Item(string name, HVRVixxyRememberScope remember, string tag, bool isWearer = true)
            {
                var go = new GameObject(name);
                go.transform.SetParent(Root.transform);
                var control = go.AddComponent<HVRVixxyControl>();
                control.address = new HVRAddressSelector { path = Test.Address(name) };
                var item = go.AddComponent<HVRVixxyMenuItem>();
                item.remember = remember;
                item.rememberTag = tag;
                item.OnHVRAvatarReady(isWearer);
                return item;
            }
        }

        /// Runs the coroutine which restores the value a frame after the avatar is ready.
        private static float Restored(HVRVixxyMenuItem item)
        {
            var restore = (IEnumerator)typeof(HVRVixxyMenuItem).GetMethod("RestoreNextFrame", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(item, null);
            while (restore.MoveNext()) { }
            return item.GetValue();
        }
    }
}
