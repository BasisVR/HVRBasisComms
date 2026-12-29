using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using HVR.Basis.Comms.OSC;
using HVR.Basis.Comms.OSC.Lyuma;
using NUnit.Framework;

namespace HVR.Basis.Comms.Tests
{
    public class OscDecoderTests
    {
        private static readonly IPEndPoint Sender = new IPEndPoint(IPAddress.Loopback, 1234);

        private static SimpleOSC.OSCMessage Message(string path, params object[] arguments) => new SimpleOSC.OSCMessage { path = path, arguments = arguments };

        private static List<SimpleOSC.OSCMessage> Decode(OscDecoder decoder, byte[] buffer, int length)
        {
            var queue = new ConcurrentQueue<SimpleOSC.OSCMessage>();
            decoder.Decode(queue, buffer, length, Sender, 7);
            return new List<SimpleOSC.OSCMessage>(queue);
        }

        [Test]
        public void Bundle_DecodesLikeSimpleOsc()
        {
            var buffer = new byte[2048];
            var length = 0;
            SimpleOSC.EncodeOSCBundleInto(buffer, ref length, new List<SimpleOSC.OSCMessage>
            {
                Message("/a", 0.25f), Message("/b", true), Message("/c", false), Message("/d", 3, "text"), Message("/avatar/parameters/e", 1f, 2f), Message("/f"),
            }, new SimpleOSC.TimeTag { secs = 1, nsecs = 2 });

            var exact = new byte[length];
            Array.Copy(buffer, exact, length);
            var queue = new ConcurrentQueue<SimpleOSC.OSCMessage>();
            SimpleOSC.DecodeOSCInto(queue, exact, 0, length, Sender, 7);
            var expected = new List<SimpleOSC.OSCMessage>(queue);

            for (var i = length; i < buffer.Length; i++) buffer[i] = 0xCD; // What an earlier, longer datagram left.
            var actual = Decode(new OscDecoder(), buffer, length);

            Assert.AreEqual(6, actual.Count);
            for (var i = 0; i < 6; i++)
            {
                Assert.AreEqual(expected[i].path, actual[i].path);
                Assert.AreEqual(expected[i].typeTag, actual[i].typeTag);
                Assert.AreEqual(expected[i].bundleId, actual[i].bundleId);
                Assert.AreEqual(expected[i].time, actual[i].time);
                Assert.AreEqual(expected[i].sender, actual[i].sender);
                CollectionAssert.AreEqual(expected[i].arguments, actual[i].arguments);
            }
        }

        [Test]
        public void TruncatedFloat_IsRefused_WhateverIsLeftInTheBuffer()
        {
            var buffer = new byte[256];
            var length = 0;
            SimpleOSC.EncodeOSCInto(buffer, ref length, Message("/a", 0.25f));
            Assert.Catch(() => Decode(new OscDecoder(), buffer, length - 2));
        }

        [TestCase(0)]
        [TestCase(-4)]
        [TestCase(-8)]
        public void BundleElementWithoutAPositiveLength_IsRefused(int elementLength)
        {
            var buffer = new byte[256];
            var length = 0;
            SimpleOSC.EncodeOSCBundleInto(buffer, ref length, new List<SimpleOSC.OSCMessage> { Message("/a", 0.25f) }, default);
            BitConverter.GetBytes(IPAddress.HostToNetworkOrder(elementLength)).CopyTo(buffer, 16);
            Assert.Throws<FormatException>(() => Decode(new OscDecoder(), buffer, length));
        }

        [Test]
        public void PathIsRemembered_WhateverTheArguments()
        {
            // Without it, the main thread would look the path up again for every message.
            var decoder = new OscDecoder();
            var buffer = new byte[256];
            OscPathInfo info = null;
            foreach (var arguments in new[] { new object[] { 1f }, new object[] { true }, new object[] { 3 }, new object[] { "text" }, new object[] { 1f, 2f }, new object[0] })
            {
                var length = 0;
                SimpleOSC.EncodeOSCInto(buffer, ref length, Message("/a/é", arguments));
                var message = Decode(decoder, buffer, length)[0];
                Assert.AreEqual("/a/é", message.path);
                CollectionAssert.AreEqual(arguments, message.arguments);
                Assert.IsNotNull(message.PathInfo);
                Assert.AreSame(info ??= message.PathInfo, message.PathInfo);
            }
        }

        [Test]
        public void PathsAreRemembered_AndForgottenWhenThereAreTooMany()
        {
            var decoder = new OscDecoder();
            var buffer = new byte[256];
            SimpleOSC.OSCMessage Send(string path)
            {
                var length = 0;
                SimpleOSC.EncodeOSCInto(buffer, ref length, Message(path, 1f));
                return Decode(decoder, buffer, length)[0];
            }

            var first = Send("/kept");
            Assert.AreSame(first.PathInfo, Send("/kept").PathInfo);
            for (var i = 0; i < OscDecoder.MaxPaths * 2 + 10; i++) Assert.AreEqual("/made/up/" + i, Send("/made/up/" + i).path);
            var again = Send("/kept");
            Assert.AreEqual("/kept", again.path);
            Assert.IsNotNull(again.PathInfo);
        }

        /// Random datagrams, most of them damaged, decoded by both.
        [Test]
        public void RandomDatagrams_DecodeLikeSimpleOsc([Values(1, 2, 3, 4)] int seed)
        {
            const int Datagrams = 10000;
            var random = new System.Random(seed);
            var decoder = new OscDecoder(); // One for all, as in the client: with its paths, and what the previous datagrams left in the buffer.
            var buffer = new byte[4096];
            random.NextBytes(buffer);
            int decoded = 0, refused = 0;
            for (var n = 0; n < Datagrams; n++)
            {
                var written = new byte[2048];
                var length = 0;
                if (random.Next(2) == 0) SimpleOSC.EncodeOSCInto(written, ref length, RandomMessage(random));
                else SimpleOSC.EncodeOSCBundleInto(written, ref length, RandomMessages(random), new SimpleOSC.TimeTag { secs = (uint)random.Next(), nsecs = (uint)random.Next() });
                for (var damage = random.Next(3); damage > 0; damage--)
                {
                    if (random.Next(3) == 0) length = Math.Max(1, length - random.Next(1, 9));
                    else written[random.Next(length)] = (byte)(random.Next(3) == 0 ? 0 : random.Next(256));
                }

                var exact = new byte[length];
                Array.Copy(written, exact, length);
                var expected = Outcome(out var expectedError, queue => SimpleOSC.DecodeOSCInto(queue, exact, 0, length, Sender, 7));
                Array.Copy(written, buffer, length);
                var actual = Outcome(out var actualError, queue => decoder.Decode(queue, buffer, length, Sender, 7));

                var datagram = $"datagram {n}: {BitConverter.ToString(exact)}";
                if (expectedError != null != (actualError != null)) Assert.Fail($"{datagram}\n{expectedError}\n{actualError}");
                CollectionAssert.AreEqual(expected, actual, datagram);
                if (expectedError == null) decoded++;
                else refused++;
            }
            Assert.Greater(decoded, Datagrams / 10);
            Assert.Greater(refused, Datagrams / 10);
        }

        private static List<string> Outcome(out Exception error, Action<ConcurrentQueue<SimpleOSC.OSCMessage>> decode)
        {
            var queue = new ConcurrentQueue<SimpleOSC.OSCMessage>();
            error = null;
            try { decode(queue); }
            catch (Exception e) { error = e; }
            var result = new List<string>();
            foreach (var m in queue) result.Add($"{m.path} {m.typeTag} {m.bundleId} {m.time.secs} {m.time.nsecs} {m.sender} {Text(m.arguments)}");
            return result;
        }

        private static string Text(object value) => value switch
        {
            null => "null",
            float f => "f" + BitConverter.SingleToInt32Bits(f),
            byte[] bytes => "b" + BitConverter.ToString(bytes),
            object[] array => "[" + string.Join(", ", Array.ConvertAll(array, Text)) + "]",
            _ => value.GetType().Name + " " + value,
        };

        private static List<SimpleOSC.OSCMessage> RandomMessages(System.Random random)
        {
            var messages = new List<SimpleOSC.OSCMessage>();
            for (var i = random.Next(1, 6); i > 0; i--) messages.Add(RandomMessage(random));
            return messages;
        }

        private static SimpleOSC.OSCMessage RandomMessage(System.Random random)
        {
            var path = "/avatar/parameters/" + new string('é', random.Next(3)) + new string('x', random.Next(5)) + random.Next(20);
            var arguments = new object[random.Next(3) > 0 ? 1 : random.Next(4)];
            for (var i = 0; i < arguments.Length; i++)
                arguments[i] = random.Next(6) switch { 0 => random.Next(), 1 => "text" + random.Next(99), 2 => random.Next(2) == 0, 3 => new byte[random.Next(9)], _ => (object)(float)random.NextDouble() };
            return Message(path, arguments);
        }
    }
}
