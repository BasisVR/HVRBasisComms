using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using HVR.Basis.Comms.OSC;
using HVR.Basis.Comms.OSC.Lyuma;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace HVR.Basis.Comms.Tests
{
    /// Not a correctness test: measures what receiving face tracking over OSC costs the main thread, and prints it (look for "[oscstress]").
    /// The messages really go through the UDP socket and the receiving thread, which are not in the measured time.
    [Category("Stress")]
    public class OscStressTests
    {
        private const int Port = 39871;
        private const int Messages = 120;
        private const int Frames = 400;
        private const int Warmup = 40;

        [Test]
        public void FaceTracking_120MessagesPerFrame()
        {
            var submit = (Action<List<SimpleOSC.OSCMessage>>)typeof(BasisOscService).GetMethod("SubmitRawMessages", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(Action<List<SimpleOSC.OSCMessage>>));
            var owner = new GameObject("OscStressOwner");
            var ownerId = owner.GetEntityId();
            var osc = new HVROsc(Port);
            using var sender = new UdpClient();
            var received = 0;
            var sum = 0f;
            try
            {
                // Registers the chat box and avatar scaling listeners, as in the client.
                BasisOscService.EnsureInitialized();
                BasisOscService.RegisterAddressReceiver(ownerId, (address, value) =>
                {
                    received++;
                    sum += value;
                });
                BasisOscService.UpdateSubscriptions(ownerId, true, Array.Empty<string>(), Array.Empty<string>());
                osc.Start();

                var buffer = new byte[256];
                var watch = new Stopwatch();
                var times = new List<double>();
                using var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
                long bytes = 0;
                var target = new IPEndPoint(IPAddress.Loopback, Port);
                for (var frame = 0; frame < Frames; frame++)
                {
                    for (var i = 0; i < Messages; i++)
                    {
                        var length = 0;
                        SimpleOSC.EncodeOSCInto(buffer, ref length, new SimpleOSC.OSCMessage { path = "/avatar/parameters/FT/v2/Stress" + i, arguments = new object[] { (frame + i) % 100 / 100f } });
                        sender.Send(buffer, length, target);
                    }

                    double elapsed = 0;
                    var expected = received + Messages;
                    var limit = Stopwatch.StartNew();
                    while (received < expected && limit.ElapsedMilliseconds < 1000)
                    {
                        Thread.Sleep(1);
                        var messages = osc.DrainReceivedMessages();
                        if (messages.Count == 0) continue;
                        var before = recorder.CurrentValue;
                        watch.Restart();
                        submit(messages);
                        watch.Stop();
                        if (frame >= Warmup) bytes += recorder.CurrentValue - before;
                        elapsed += watch.Elapsed.TotalMilliseconds;
                    }
                    Assert.AreEqual(expected, received, "messages were lost");
                    if (frame >= Warmup) times.Add(elapsed);
                }
                times.Sort();
                Debug.Log($"[oscstress] {Messages} messages per frame, main thread: median {times[times.Count / 2] * 1000.0:F1} us/frame, {bytes / times.Count} bytes/frame");
            }
            finally
            {
                osc.Finish();
                BasisOscService.UnregisterAddressReceiver(ownerId);
                BasisOscService.ClearSubscriptions(ownerId);
                Object.DestroyImmediate(owner);
            }
        }
    }
}
