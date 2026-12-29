using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using HVR.Basis.Comms.OSC.Lyuma;
using NUnit.Framework;

namespace HVR.Basis.Comms.Tests
{
    public class SimpleOscBundleTests
    {
        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(-4)]
        [TestCase(-8)]
        public void ElementWithoutAPositiveLength_IsRefused(int elementLength)
        {
            var buffer = new byte[256];
            var length = 0;
            SimpleOSC.EncodeOSCBundleInto(buffer, ref length, new List<SimpleOSC.OSCMessage> { new SimpleOSC.OSCMessage { path = "/a", arguments = new object[] { 0.25f } } }, default);
            BitConverter.GetBytes(IPAddress.HostToNetworkOrder(elementLength)).CopyTo(buffer, 16);

            var queue = new ConcurrentQueue<SimpleOSC.OSCMessage>();
            Exception thrown = null;
            // On another thread, so that the test fails instead of never ending.
            var thread = new Thread(() =>
            {
                try { SimpleOSC.DecodeOSCInto(queue, buffer, 0, length); }
                catch (Exception e) { thrown = e; }
            }) { IsBackground = true };
            thread.Start();
            var ended = thread.Join(2000);
            if (!ended) thread.Abort();

            Assert.IsTrue(ended, "the decoder must not loop forever");
            Assert.IsInstanceOf<FormatException>(thrown);
            Assert.IsEmpty(queue);
        }
    }
}
