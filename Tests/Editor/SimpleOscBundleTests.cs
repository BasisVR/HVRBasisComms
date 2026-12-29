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

        /// It has to be refused before making room for it, which is a FormatException. Making the array first throws something else.
        [TestCase(5)]
        [TestCase(int.MaxValue)]
        [TestCase(-1)]
        [TestCase(int.MinValue)]
        public void ABlobLargerThanThePacket_IsRefusedWithoutMakingRoomForIt(int length)
        {
            var packet = new byte[] { (byte)'/', (byte)'a', 0, 0, (byte)',', (byte)'b', 0, 0, 0, 0, 0, 0, 1, 2, 3, 4 };
            System.BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(length)).CopyTo(packet, 8);
            var received = new System.Collections.Concurrent.ConcurrentQueue<SimpleOSC.OSCMessage>();
            Assert.Throws<System.FormatException>(() => SimpleOSC.DecodeOSCInto(received, packet, 0, packet.Length));
            Assert.IsTrue(received.IsEmpty);
        }

        [Test]
        public void ABlobWhichFillsThePacket_IsReceived()
        {
            var packet = new byte[] { (byte)'/', (byte)'a', 0, 0, (byte)',', (byte)'b', 0, 0, 0, 0, 0, 4, 1, 2, 3, 4 };
            var received = new System.Collections.Concurrent.ConcurrentQueue<SimpleOSC.OSCMessage>();
            SimpleOSC.DecodeOSCInto(received, packet, 0, packet.Length);
            Assert.IsTrue(received.TryDequeue(out var message));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, (byte[])message.arguments[0]);
        }
    }
}
