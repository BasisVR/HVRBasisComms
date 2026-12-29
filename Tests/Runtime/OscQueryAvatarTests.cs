using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Basis.Scripts.BasisSdk;
using HVR.Basis.Comms.HVRUtility;
using HVR.Basis.Comms.OSC;
using HVR.Basis.Comms.OSC.Lyuma;
using HVR.Osushi;
using HVR.Vixxy;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// The addresses of an avatar which other programs can find.
    public class OscQueryAvatarTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        private readonly List<GameObject> _toDestroy = new List<GameObject>();
        private OSCAcquisitionServer _server;

        [SetUp]
        public void SetUp()
        {
            DestroyServer();
            // Inactive: it answers, without opening the ports.
            var go = New("OscQueryServer");
            go.SetActive(false);
            _server = go.AddComponent<OSCAcquisitionServer>();
            typeof(OSCAcquisitionServer).GetField("_sceneInstance", Private).SetValue(null, _server);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _toDestroy) if (go != null) Destroy(go);
            _toDestroy.Clear();
            DestroyServer();
        }

        private static void DestroyServer()
        {
            var field = typeof(OSCAcquisitionServer).GetField("_sceneInstance", Private);
            var existing = (OSCAcquisitionServer)field.GetValue(null);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
            field.SetValue(null, null);
        }

        private GameObject New(string name)
        {
            var go = new GameObject(name);
            _toDestroy.Add(go);
            return go;
        }

        private string Response(string url) => (string)typeof(OSCAcquisitionServer).GetMethod("GetOscQueryResponse", Private).Invoke(_server, new object[] { url });

        /// What another program receives, or null if there is nothing at that address.
        private JObject Query(string url)
        {
            var response = Response(url);
            return response == null ? null : JObject.Parse(response);
        }

        [Test]
        public void AControl_IsShown_WithItsRange_AndCanBeSetThere()
        {
            var avatar = NewAvatar();
            var control = NewControl(avatar, "Clothes/Hat é", -1f, 0f, 3f);
            Ready(avatar);
            Tick(avatar);

            AssertShown("Clothes/Hat é", -1f, 3f);
            BasisOscService.SubmitRawMessages(new List<SimpleOSC.OSCMessage> { new SimpleOSC.OSCMessage { path = (string)Node("Clothes/Hat é")["FULL_PATH"], arguments = new object[] { 2f } } });
            Tick(avatar);
            Assert.AreEqual(2f, control.ActuatedValue);
        }

        [Test]
        public void TheValue_IsTheCurrentOne_WheneverItIsAskedFor()
        {
            var store = AcquisitionService.SceneInstance.VariableStore;
            var addressId = HVRAddress.AddressToId("Q/Value");
            var avatar = NewAvatar();
            NewControl(avatar, "Q/Value", 0f, 3f).defaultValue = 2f;
            NewControl(avatar, "Q/Calculated", 0f, 1f);
            NewAggregator(avatar, "Q/Calculated", ("Q/ValueInput", -2f, 2f));
            Ready(avatar);
            Tick(avatar);
            Assert.AreEqual(2f, Value("Q/Value"));
            Assert.AreEqual(0f, Value("Q/ValueInput"));

            // Without a tick
            store.Submit(addressId, 0.25f);
            store.Submit(HVRAddress.AddressToId("Q/ValueInput"), -1.5f);
            Assert.AreEqual(0.25f, Value("Q/Value"));
            Assert.AreEqual(-1.5f, Value("Q/ValueInput"));

            BasisOscService.SubmitRawMessages(new List<SimpleOSC.OSCMessage> { new SimpleOSC.OSCMessage { path = "/avatar/parameters/Q/Value", arguments = new object[] { 3f } } });
            Tick(avatar);
            Assert.AreEqual(3f, Value("Q/Value"));
            Assert.AreEqual(3f, (float)Query("/")["CONTENTS"]["avatar"]["CONTENTS"]["parameters"]["CONTENTS"]["Q"]["CONTENTS"]["Value"]["VALUE"][0], "as a part of everything");
            Assert.AreEqual(3f, System.Threading.Tasks.Task.Run(() => Value("Q/Value")).Result, "on another thread, like the server does");

            store.Submit(addressId, float.PositiveInfinity);
            Assert.AreEqual(float.MaxValue, Value("Q/Value"));

            float Value(string address) => (float)Node(address)["VALUE"][0];
        }

        [Test]
        public void OnlyWhatIsMeantToBeSetFromOutside_IsShown()
        {
            var avatar = NewAvatar();
            NewControl(avatar, "Q/Shown", 0f, 1f);
            NewControl(avatar, HVRAddress.System.User.VoiceGain.address, 0f, 1f);
            NewControl(avatar, "Q/Measured", 0f, 1f);
            NewControl(avatar, "Q/Calculated", 0f, 1f);
            NewControl(avatar, "/custom/path", 0f, 1f);
            NewControl(avatar, "/avatar/parameters/Q/Wrong", 0f, 1f); // The messages to that path change Q/Wrong instead
            NewControl(avatar, "/", 0f, 1f);
            NewControl(avatar, "Q/Slash/", 0f, 1f);
            var measure = NewChild(avatar, "Measure").AddComponent<HVRMeasure>();
            measure.valueAddress = new HVRAddressSelectorToggle { isActive = true, address = new HVRAddressSelector { path = "Q/Measured" } };
            var before = Response("/chatbox");
            NewAggregator(avatar, "Q/Calculated", ("Q/Input", -2f, 2f), ("Q/Measured", 0f, 5f), (HVRAddress.System.User.VoiceGain.address, 0f, 1f));
            Ready(avatar);
            Tick(avatar);

            CollectionAssert.AreEquivalent(new[] { "/avatar/parameters/Q/Shown", "/avatar/parameters/Q/Input", "/custom/path" }, Shown());
            AssertShown("Q/Input", -2f, 2f);
            Assert.AreEqual(before, Response("/chatbox"));
        }

        [Test]
        public void AGeneratedAddress_IsShown_AndCanBeSetThere()
        {
            var avatar = NewAvatar();
            var first = NewControl(avatar, "", 0f, 1f);
            var second = NewControl(avatar, "", 0f, 1f); // An object with the same name
            var third = NewControl(avatar, "", 0f, 1f);
            third.gameObject.name = "Other é?";
            Ready(avatar);
            Tick(avatar);
            Assert.AreEqual(3, Shown().Length);
            foreach (var control in new[] { first, second, third }) AssertShown(control.Address, 0f, 1f);
            BasisOscService.SubmitRawMessages(new List<SimpleOSC.OSCMessage> { new SimpleOSC.OSCMessage { path = (string)Node(second.Address)["FULL_PATH"], arguments = new object[] { 1f } } });
            Tick(avatar);
            Assert.AreEqual((0f, 1f, 0f), (first.ActuatedValue, second.ActuatedValue, third.ActuatedValue));
        }

        [TestCase(nameof(HVRVixxyTitleSelection.UseObjectName), "Object é")]
        [TestCase(nameof(HVRVixxyTitleSelection.UseCustomTitle), "Title")]
        [TestCase(nameof(HVRVixxyTitleSelection.UseCustomTitleAndChoices), "Title")]
        [TestCase(nameof(HVRVixxyTitleSelection.UseChoicesOnly), "Off / On")]
        public void TheDescription_IsTheTitleOfTheMenuItem(string selection, string expected)
        {
            var avatar = NewAvatar();
            var same = NewControl(avatar, "Q/Same", 0f, 1f);
            same.gameObject.name = "Object é";
            var elsewhere = NewControl(avatar, "", 0f, 1f);
            var elsewhereItem = NewChild(avatar, "Object é").AddComponent<HVRVixxyMenuItem>();
            elsewhereItem.control = elsewhere;
            foreach (var item in new[] { same.gameObject.AddComponent<HVRVixxyMenuItem>(), elsewhereItem })
            {
                item.titleSelection = Enum.Parse<HVRVixxyTitleSelection>(selection);
                item.title = " Title ";
            }
            foreach (var control in new[] { same, elsewhere })
            {
                control.choices[0].title = "Off";
                control.choices[1].title = "On";
            }
            NewControl(avatar, "Q/WithoutMenu", 0f, 1f);
            Ready(avatar);
            Tick(avatar);
            Assert.AreEqual(expected, (string)Node("Q/Same")["DESCRIPTION"]);
            Assert.AreEqual(expected, (string)Node(elsewhere.Address)["DESCRIPTION"]);
            Assert.IsNull(Node("Q/WithoutMenu")["DESCRIPTION"]);

            var owner = New("Script").GetEntityId();
            _server.UpdateSubscriptions(owner, new[] { "/avatar/parameters/Q/Same" }, null);
            Destroy(avatar);
            Assert.IsNull(Node("Q/Same")["DESCRIPTION"]);
        }

        [Test]
        public void AMenuItemWithoutATitle_OrWithoutAControl_GivesNoDescription()
        {
            var avatar = NewAvatar();
            var item = NewControl(avatar, "Q/A", 0f, 1f).gameObject.AddComponent<HVRVixxyMenuItem>();
            item.titleSelection = HVRVixxyTitleSelection.UseChoicesOnly;
            item.title = " ";
            NewChild(avatar, "Nothing").AddComponent<HVRVixxyMenuItem>();
            Ready(avatar);
            Tick(avatar);
            AssertShown("Q/A", 0f, 1f);
            Assert.IsNull(Node("Q/A")["DESCRIPTION"]);
        }

        [Test]
        public void SeveralUsesOfAnAddress_AreShownOnce_WithTheLargestRange()
        {
            var avatar = NewAvatar();
            NewControl(avatar, "Q/A", 0f, 1f);
            NewControl(avatar, "Q/A", -1f, 0.5f);
            NewAggregator(avatar, "Q/Out", ("Q/A", 0f, 4f));
            Ready(avatar);
            Tick(avatar);
            AssertShown("Q/A", -1f, 4f);
            Assert.AreEqual(1, Shown().Length);
        }

        [Test]
        public void TheAddresses_FollowTheControls()
        {
            var avatar = NewAvatar();
            var a = NewControl(avatar, "Q/A", 0f, 1f);
            var wide = NewControl(avatar, "Q/B", 0f, 5f);
            NewControl(avatar, "Q/B", 0f, 1f);
            var aggregator = NewAggregator(avatar, "Q/Out", ("Q/C", 0f, 1f));
            Ready(avatar);
            Tick(avatar);
            Assert.AreEqual(3, Shown().Length);

            Destroy(a.gameObject);
            Destroy(wide.gameObject);
            foreach (var calculation in aggregator.Calculations) calculation.Unregister();
            Tick(avatar);
            CollectionAssert.AreEqual(new[] { "/avatar/parameters/Q/B" }, Shown());
            AssertShown("Q/B", 0f, 1f);

            NewControl(avatar, "Q/D", 0f, 1f).OnHVRAvatarReady(true);
            Tick(avatar);
            AssertShown("Q/D", 0f, 1f);

            Destroy(avatar);
            CollectionAssert.IsEmpty(Shown());
            Assert.IsNull(Query("/avatar/parameters/Q"), "nothing is left behind");
        }

        [Test]
        public void WhenAnAvatarReplacesAnother_TheAddressesOfTheNewOneStay()
        {
            var old = NewAvatar();
            NewControl(old, "Q/Both", 0f, 3f);
            NewControl(old, "Q/Old", 0f, 1f);
            Ready(old);
            Tick(old);
            var next = NewAvatar();
            NewControl(next, "Q/Both", 0f, 1f);
            Ready(next);
            Tick(next);
            Assert.AreEqual(2, Shown().Length);

            Destroy(old);
            CollectionAssert.AreEqual(new[] { "/avatar/parameters/Q/Both" }, Shown());
            AssertShown("Q/Both", 0f, 1f);
        }

        [Test]
        public void AnAvatarWhichDoesNotReceiveOsc_IsNotShown()
        {
            var avatar = NewAvatar(receives: false);
            NewControl(avatar, "Q/A", 0f, 1f);
            Ready(avatar);
            Tick(avatar);
            CollectionAssert.IsEmpty(Shown());

            // Face tracking adds it once the avatar is ready.
            var acquisition = NewChild(avatar, "Osc").AddComponent<OSCAcquisition>();
            Tick(avatar);
            CollectionAssert.IsEmpty(Shown());
            Receive(avatar, acquisition, false);
            Tick(avatar);
            CollectionAssert.IsEmpty(Shown(), "the avatar of someone else");
            Receive(avatar, acquisition, true);
            Tick(avatar);
            AssertShown("Q/A", 0f, 1f);

            Destroy(acquisition.gameObject);
            Tick(avatar);
            CollectionAssert.IsEmpty(Shown());
        }

        [Test]
        public void WhatWasAlreadyThere_IsNotChanged()
        {
            _server.PublishValue("Q/Published", OscData.Float32(0.5f));
            var before = Response("/");
            var avatar = NewAvatar();
            foreach (var address in new[] { "FT/v2/JawOpen", "/avatar/change", "/chatbox/input", "Q/Published" }) NewControl(avatar, address, 0f, 1f);
            Ready(avatar);
            Tick(avatar);
            Assert.AreEqual(before, Response("/"));
            Destroy(avatar);
            Assert.AreEqual(before, Response("/"));
        }

        [Test]
        public void PublishingAnAddressOfTheAvatar_KeepsTheValue()
        {
            var avatar = NewAvatar();
            NewControl(avatar, "Q/A", 0f, 1f);
            Ready(avatar);
            Tick(avatar);
            _server.PublishValue("Q/A", OscData.Float32(0.5f));
            NewControl(avatar, "Q/B", 0f, 1f).OnHVRAvatarReady(true);
            Tick(avatar);
            Destroy(avatar);
            var node = Node("Q/A");
            Assert.AreEqual(3, (int)node["ACCESS"]);
            Assert.AreEqual(0.5f, (float)node["VALUE"][0]);
        }

        [Test]
        public void ASubscriptionToTheSameAddress_StaysWithoutTheAvatar_AndTheOtherWayAround([Values(false, true)] bool subscribedFirst, [Values(false, true)] bool prefix)
        {
            var owner = New("Script").GetEntityId();
            var paths = new[] { "/avatar/parameters/Q/A" };
            void Subscribe() => _server.UpdateSubscriptions(owner, prefix ? null : paths, prefix ? paths : null);

            if (subscribedFirst) Subscribe();
            var avatar = NewAvatar();
            NewControl(avatar, "Q/A", 0f, 1f);
            Ready(avatar);
            Tick(avatar);
            if (!subscribedFirst) Subscribe();
            AssertShown("Q/A", 0f, 1f);

            _server.ClearSubscriptions(owner);
            AssertShown("Q/A", 0f, 1f);
            Subscribe();
            Destroy(avatar);
            var node = Node("Q/A");
            Assert.AreEqual(prefix ? 0 : 2, (int)node["ACCESS"]);
            Assert.IsNull(node["TYPE"]);
            Assert.IsNull(node["VALUE"]);
            Assert.IsNull(node["RANGE"]);
            _server.ClearSubscriptions(owner);
            Assert.IsNull(Node("Q/A"));
        }

        [Test]
        public void OtherPrograms_AreToldOnlyWhenThereIsSomethingNew()
        {
            var a = new Dictionary<string, OsushiInput> { ["/avatar/parameters/Q/A"] = new OsushiInput { Range = new OsushiRange { MAX = 1f } } };
            var wider = new Dictionary<string, OsushiInput> { ["/avatar/parameters/Q/A"] = new OsushiInput { Range = new OsushiRange { MAX = 2f } } };
            var described = new Dictionary<string, OsushiInput> { ["/avatar/parameters/Q/A"] = new OsushiInput { Range = new OsushiRange { MAX = 2f }, Description = "A" } };
            var owner = New("Avatar").GetEntityId();
            bool Update(Dictionary<string, OsushiInput> addresses) => (bool)typeof(OSCAcquisitionServer).GetMethod("UpdateAvatarAddresses", Private).Invoke(_server, new object[] { owner, addresses });

            Assert.IsTrue(Update(a));
            Assert.IsFalse(Update(a));
            Assert.IsTrue(Update(wider));
            Assert.IsTrue(Update(described));
            Assert.IsFalse(Update(described));
            Assert.IsFalse(Update(null));
            Assert.IsFalse(Update(new Dictionary<string, OsushiInput>()));
            Assert.IsTrue(Update(a));
        }

        // ---------- helpers ----------

        private JObject Node(string address) => Query("/avatar/parameters/" + Uri.EscapeDataString(address).Replace("%2F", "/"));

        private void AssertShown(string address, float min, float max)
        {
            var node = Node(address);
            Assert.IsNotNull(node, address);
            Assert.AreEqual("/avatar/parameters/" + address, (string)node["FULL_PATH"]);
            Assert.AreEqual(3, (int)node["ACCESS"], "it can be read and written");
            Assert.AreEqual(1, ((JArray)node["VALUE"]).Count);
            Assert.AreEqual(JTokenType.Float, node["VALUE"][0].Type);
            Assert.AreEqual("f", (string)node["TYPE"]);
            Assert.AreEqual(1, ((JArray)node["RANGE"]).Count);
            Assert.AreEqual((min, max), ((float)node["RANGE"][0]["MIN"], (float)node["RANGE"][0]["MAX"]));
        }

        /// The paths which come from an avatar: they are the only ones with a range.
        private string[] Shown() => Query("/").DescendantsAndSelf().OfType<JObject>().Where(node => node["RANGE"] != null).Select(node => (string)node["FULL_PATH"]).ToArray();

        private GameObject NewAvatar(bool receives = true)
        {
            var avatar = New("Avatar");
            avatar.SetActive(false);
            avatar.AddComponent<BasisAvatar>().IsOwnedLocally = true;
            var comms = avatar.AddComponent<HVRAvatarComms>();
            typeof(HVRAvatarComms).GetProperty(nameof(HVRAvatarComms.VariableStore)).SetValue(comms, AcquisitionService.SceneInstance.VariableStore);
            if (receives) NewChild(avatar, "Osc").AddComponent<OSCAcquisition>();
            return avatar;
        }

        /// These objects were never active, in which case Unity does not call OnDestroy.
        private static void Destroy(GameObject go)
        {
            foreach (var component in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component is OSCAcquisition or HVRVixxyControl or HVRVixxyAggregator or HVRVixxyOrchestrator) component.GetType().GetMethod("OnDestroy", Private).Invoke(component, null);
            }
            Object.DestroyImmediate(go);
        }

        private static GameObject NewChild(GameObject avatar, string name)
        {
            var child = new GameObject(name);
            child.transform.SetParent(avatar.transform);
            return child;
        }

        private static HVRVixxyControl NewControl(GameObject avatar, string address, params float[] choices)
        {
            var control = NewChild(avatar, "Control").AddComponent<HVRVixxyControl>();
            control.networked = false;
            control.address.path = address;
            control.choices = choices.Select(value => new HVRVixxyChoiceControl { value = value }).ToArray();
            return control;
        }

        private static HVRVixxyAggregator NewAggregator(GameObject avatar, string output, params (string address, float min, float max)[] inputs)
        {
            var aggregator = NewChild(avatar, "Aggregator").AddComponent<HVRVixxyAggregator>();
            aggregator.variables = new[]
            {
                new HVRVixxyAggregatorVariable
                {
                    output = new HVRAddressSelector { path = output },
                    steps = inputs.Select((input, i) =>
                    {
                        var step = HVRVixxyAggregatorStep.New(i == 0 ? HVRVixxyAggregatorOperation.Start : HVRVixxyAggregatorOperation.Add);
                        step.address.path = input.address;
                        return step;
                    }).ToArray(),
                    inputRanges = inputs.Select(input => new HVRVixxyAggregatorInputRange { address = input.address, min = input.min, max = input.max }).ToArray(),
                },
            };
            return aggregator;
        }

        /// What HVRAvatarComms does when the avatar of the wearer is ready.
        private static void Ready(GameObject avatar)
        {
            foreach (var acquisition in avatar.GetComponentsInChildren<OSCAcquisition>(true)) Receive(avatar, acquisition, true);
            foreach (var initializable in avatar.GetComponentsInChildren<IHVRInitializable>(true))
            {
                if (initializable is HVRVixxyAggregator or HVRVixxyControl) initializable.OnHVRAvatarReady(true);
            }
        }

        private static void Receive(GameObject avatar, OSCAcquisition acquisition, bool isWearer)
        {
            // The avatar is inactive, so it does not find these by itself.
            typeof(OSCAcquisition).GetField("avatar", Private).SetValue(acquisition, avatar.GetComponent<BasisAvatar>());
            typeof(OSCAcquisition).GetField("acquisitionService", Private).SetValue(acquisition, AcquisitionService.SceneInstance);
            typeof(OSCAcquisition).GetField("_oscOwnerId", Private).SetValue(acquisition, acquisition.gameObject.GetEntityId());
            acquisition.OnAvatarReady(isWearer);
        }

        private static void Tick(GameObject avatar) => avatar.GetComponentInChildren<HVRVixxyOrchestrator>(true).SimulateTick();
    }
}
