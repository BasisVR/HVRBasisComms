using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using HVR.Basis.Comms.OSC;
using HVR.Osushi;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// What other programs see when they ask what can be sent and received, whatever the avatar.
    public class OscQueryTests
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
            foreach (var go in _toDestroy) if (go != null) Object.DestroyImmediate(go);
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
        public void HostInfo_SaysWhereToSend([Values("/?HOST_INFO", "?HOST_INFO", "/avatar?HOST_INFO")] string url)
        {
            var info = Query(url);
            Assert.AreEqual("Basis", (string)info["NAME"]);
            Assert.AreEqual("127.0.0.1", (string)info["OSC_IP"]);
            Assert.AreEqual(9000, (int)info["OSC_PORT"]);
            Assert.AreEqual("UDP", (string)info["OSC_TRANSPORT"]);
            Assert.IsTrue((bool)info["EXTENSIONS"]["TYPE"]);
            Assert.IsTrue((bool)info["EXTENSIONS"]["VALUE"]);
        }

        [Test]
        public void TheRoot_HasTheAvatarAndTheChatBox([Values("/", "", null, "/?x=1")] string url)
        {
            var root = Query(url);
            Assert.AreEqual("/", (string)root["FULL_PATH"]);
            CollectionAssert.AreEquivalent(new[] { "avatar", "chatbox" }, Names(root));
            CollectionAssert.AreEquivalent(new[] { "change", "name", "avatarfullfacetracking", "parameters" }, Names(root["CONTENTS"]["avatar"]));
            Assert.AreEqual(2, (int)root["CONTENTS"]["chatbox"]["CONTENTS"]["input"]["ACCESS"], "the chat box can only be written");
        }

        [Test]
        public void EveryPath_IsTheOneToAskFor()
        {
            var count = 0;
            Check(Query("/"));
            Assert.Greater(count, 90);

            void Check(JToken node)
            {
                count++;
                var path = (string)node["FULL_PATH"];
                Assert.AreEqual(path, (string)Query(path)["FULL_PATH"]);
                if (node["CONTENTS"] is not JObject contents) return;
                foreach (var child in contents.Properties())
                {
                    Assert.AreEqual(path.TrimEnd('/') + "/" + child.Name, (string)child.Value["FULL_PATH"]);
                    Check(child.Value);
                }
            }
        }

        [Test]
        public void FaceTracking_IsAlwaysThere()
        {
            var faceTracking = Query("/avatar/parameters/FT/v2");
            CollectionAssert.AreEquivalent(OsushiUtil.FaceTrackingParameterNames, Names(faceTracking));
            foreach (var parameter in ((JObject)faceTracking["CONTENTS"]).PropertyValues())
            {
                Assert.AreEqual(3, (int)parameter["ACCESS"]);
                Assert.AreEqual("f", (string)parameter["TYPE"]);
                Assert.AreEqual(1, ((JArray)parameter["VALUE"]).Count);
            }
        }

        [Test]
        public void TheAvatar_SaysIfItTakesNativeFaceTracking([Values(false, true)] bool native)
        {
            var before = OSCAcquisitionServer.NativeFaceData;
            try
            {
                OSCAcquisitionServer.NativeFaceData = native;
                var node = Query("/avatar/avatarfullfacetracking");
                Assert.AreEqual(native ? "T" : "F", (string)node["TYPE"]);
                Assert.AreEqual(native, (bool)node["VALUE"][0]);
            }
            finally
            {
                OSCAcquisitionServer.NativeFaceData = before;
            }
        }

        [Test]
        public void WhatDoesNotExist_HasNoAnswer([Values("/nothing", "/avatar/nothing", "/avatar/change/nothing", "/avatar/parameters/FT/v2/jawopen")] string url) => Assert.IsNull(Response(url));

        [Test]
        public void PublishedValues_AreShown_AndReplaced()
        {
            _server.PublishValue("Some/Name with spaces é", OscData.Float32(0.5f));
            var node = Query("/avatar/parameters/Some/Name%20with%20spaces%20%C3%A9?x=1");
            Assert.AreEqual("/avatar/parameters/Some/Name with spaces é", (string)node["FULL_PATH"]);
            Assert.AreEqual(3, (int)node["ACCESS"]);
            Assert.AreEqual(0.5f, (float)node["VALUE"][0]);

            _server.PublishValues("Some/Name with spaces é", new[] { OscData.String("a"), OscData.Boolean(true) });
            node = Query("/avatar/parameters/Some/Name with spaces é");
            CollectionAssert.AreEqual(new object[] { "a", true }, node["VALUE"].Select(v => ((JValue)v).Value));

            _server.PublishValue("/elsewhere", OscData.Float32(1f));
            Assert.IsNotNull(Query("/elsewhere"), "a complete path is kept");
            _server.PublishValue(" ", OscData.Float32(1f)); // Ignored
        }

        [Test]
        public void Subscriptions_AreShown_UntilNobodyWantsThem()
        {
            var (first, second) = (New("a").GetEntityId(), New("b").GetEntityId());
            _server.UpdateSubscriptions(first, new[] { "/avatar/parameters/X/Y", "Z/" }, null);
            _server.UpdateSubscriptions(second, new[] { "/avatar/parameters/X/Y" }, new[] { "/avatar/parameters/X" });
            var node = Query("/avatar/parameters/X/Y");
            Assert.AreEqual(2, (int)node["ACCESS"]);
            Assert.IsNull(node["TYPE"]);
            Assert.IsNotNull(Query("/Z"));

            _server.ClearSubscriptions(first);
            Assert.IsNull(Query("/Z"));
            Assert.AreEqual(2, (int)Query("/avatar/parameters/X/Y")["ACCESS"], "the other one still wants it");

            _server.ClearSubscriptions(second);
            Assert.IsNull(Query("/avatar/parameters/X/Y"));
            Assert.IsNull(Query("/avatar/parameters/X"));
            CollectionAssert.AreEqual(new[] { "FT" }, Names(Query("/avatar/parameters")));
        }

        [Test]
        public void ASubscribedPrefix_Stays_WhenThePathsBelowItGo()
        {
            var (first, second) = (New("a").GetEntityId(), New("b").GetEntityId());
            _server.UpdateSubscriptions(first, null, new[] { "/avatar/parameters/X" });
            _server.UpdateSubscriptions(second, new[] { "/avatar/parameters/X/Y/Z" }, null);
            _server.ClearSubscriptions(second);
            Assert.IsNull(Query("/avatar/parameters/X/Y"));
            Assert.AreEqual(0, (int)Query("/avatar/parameters/X")["ACCESS"], "only a part of the paths");
            _server.ClearSubscriptions(first);
            Assert.IsNull(Query("/avatar/parameters/X"));
        }

        [Test]
        public void SubscribingToWhatIsAlreadyThere_ChangesNothing()
        {
            var owner = New("a").GetEntityId();
            _server.PublishValue("Published", OscData.Float32(0.5f));
            var before = Response("/");
            _server.UpdateSubscriptions(owner, new[] { "/avatar/parameters/Published", "/avatar/parameters/FT/v2/JawOpen", "/avatar/change" }, new[] { "/avatar" });
            Assert.AreEqual(before, Response("/"));
            _server.ClearSubscriptions(owner);
            Assert.AreEqual(before, Response("/"));
        }

        [Test]
        public void OverHttp_AnswersAndRefuses()
        {
            var query = new OsushiQuery(Response, 9000);
            try
            {
                query.Start();
                var listenerField = typeof(OsushiQuery).GetField("_listener", Private);
                HttpListener listener = null;
                for (var wait = 0; wait < 2000 && listener == null; wait++)
                {
                    listener = (HttpListener)listenerField.GetValue(query);
                    if (listener == null) System.Threading.Thread.Sleep(1);
                }
                Assert.IsNotNull(listener, "it did not start");
                var address = listener.Prefixes.First(p => p.Contains("127.0.0.1"));

                using var client = new WebClient { Encoding = System.Text.Encoding.UTF8, Proxy = null };
                _server.PublishValue("é", OscData.Float32(0.5f));
                Assert.AreEqual(Response("/"), client.DownloadString(address));
                Assert.AreEqual("application/json", client.ResponseHeaders["Content-Type"]);
                Assert.AreEqual("/avatar/parameters/é", (string)JObject.Parse(client.DownloadString(address + "avatar/parameters/%C3%A9"))["FULL_PATH"]);
                Assert.AreEqual(9000, (int)JObject.Parse(client.DownloadString(address + "?HOST_INFO"))["OSC_PORT"]);

                var error = Assert.Throws<WebException>(() => client.DownloadString(address + "nothing"));
                Assert.AreEqual(HttpStatusCode.NotFound, ((HttpWebResponse)error.Response).StatusCode);
                Assert.AreEqual(Response("/"), client.DownloadString(address), "it still answers after that");
            }
            finally
            {
                query.Stop();
            }
        }

        private static string[] Names(JToken node) => ((JObject)node["CONTENTS"]).Properties().Select(p => p.Name).ToArray();
    }
}
