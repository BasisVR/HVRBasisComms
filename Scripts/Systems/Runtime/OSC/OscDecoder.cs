using System;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using HVR.Basis.Comms.OSC.Lyuma;

namespace HVR.Basis.Comms.OSC
{
    /// Decodes datagrams out of a buffer that is used again for the next one. Messages with a single float or bool are decoded without
    /// allocating, once their path was seen; all the others, and everything unusual, go through SimpleOSC.DecodeOSCInto.
    /// Used by one thread.
    internal sealed class OscDecoder
    {
        // Programs send the same few hundred paths. The limit keeps one that makes up paths from filling the memory: they are then all
        // forgotten, and the ones still in use are made again.
        internal const int MaxPaths = 4096;
        private const int BucketCount = 8192; // Power of two, larger than MaxPaths: there is always an empty bucket.
        private const int BundleHeaderLength = 16;
        private static readonly byte[] BundleName = { (byte)'#', (byte)'b', (byte)'u', (byte)'n', (byte)'d', (byte)'l', (byte)'e', 0 };

        private struct Bucket
        {
            public uint Hash;
            public byte[] Bytes;
            public OscPathInfo Info;
        }

        private readonly Bucket[] _buckets = new Bucket[BucketCount];
        private int _pathCount;
        private readonly ConcurrentQueue<SimpleOSC.OSCMessage> _decodedBySimpleOsc = new ConcurrentQueue<SimpleOSC.OSCMessage>();

        internal void Decode(ConcurrentQueue<SimpleOSC.OSCMessage> output, byte[] buffer, int length, IPEndPoint sender, uint bundleId)
        {
            // Only made for a datagram that has something the quick way does not decode. That code relies on the end of the array to notice
            // truncated messages, so it must not be given the shared buffer.
            byte[] exact = null;

            if (length <= 20 || !new ReadOnlySpan<byte>(buffer, 0, 8).SequenceEqual(BundleName))
            {
                DecodeMessage(output, buffer, 0, length, sender, 0, default, 0, bundleId, ref exact);
                return;
            }

            var time = new SimpleOSC.TimeTag { secs = (uint)ReadInt32(buffer, 8), nsecs = (uint)ReadInt32(buffer, 12) };
            int offset = BundleHeaderLength;
            while (offset < length)
            {
                if (length - offset < 4) throw new FormatException("OSC bundle ends inside the length of an element");
                int elementLength = ReadInt32(buffer, offset);
                if (elementLength <= 0) throw new FormatException("OSC bundle element with length " + elementLength);
                offset += 4;
                DecodeMessage(output, buffer, offset, length, sender, bundleId, time, elementLength, bundleId, ref exact);
                if (elementLength > length - offset) return;
                offset += elementLength;
            }
        }

        private void DecodeMessage(ConcurrentQueue<SimpleOSC.OSCMessage> output, byte[] buffer, int offset, int end, IPEndPoint sender,
            uint messageBundleId, SimpleOSC.TimeTag time, int elementLength, uint bundleId, ref byte[] exact)
        {
            var message = new SimpleOSC.OSCMessage { sender = sender, bundleId = messageBundleId, time = time };
            // FNV-1a, while looking for the end of the path.
            uint hash = 2166136261;
            int pathEnd = offset;
            while (pathEnd < end && buffer[pathEnd] != 0)
            {
                hash = (hash ^ buffer[pathEnd]) * 16777619;
                pathEnd++;
            }

            if (TryDecodeSingleValue(buffer, pathEnd, end, ref message))
            {
                message.SetPath(FindOrAddPath(new ReadOnlySpan<byte>(buffer, offset, pathEnd - offset), hash));
                output.Enqueue(message);
                return;
            }

            if (exact == null)
            {
                exact = new byte[end];
                Buffer.BlockCopy(buffer, 0, exact, 0, end);
            }
            SimpleOSC.DecodeOSCInto(_decodedBySimpleOsc, exact, offset, offset == 0 ? end : elementLength, sender, bundleId, time, messageBundleId);
            // At most one, as bundles are not decoded there. Its path is remembered too, so that the main thread does not look it up again.
            while (_decodedBySimpleOsc.TryDequeue(out message))
            {
                message.SetPath(FindOrAddPath(new ReadOnlySpan<byte>(buffer, offset, pathEnd - offset), hash));
                output.Enqueue(message);
            }
        }

        private static bool TryDecodeSingleValue(byte[] buffer, int pathEnd, int end, ref SimpleOSC.OSCMessage message)
        {
            // The path is padded to 4 bytes, then the type tag: a comma, one letter, two zeros.
            int tag = (pathEnd + 4) & ~3;
            if (tag + 3 > end || buffer[tag] != ',' || buffer[tag + 2] != 0) return false;
            int value = (tag + 6) & ~3;
            switch (buffer[tag + 1])
            {
                case (byte)'f':
                    if (value + 4 > end) return false;
                    message.typeTag = ",f";
                    message.SetSingleFloat(BitConverter.Int32BitsToSingle(ReadInt32(buffer, value)));
                    break;
                case (byte)'T':
                    message.typeTag = ",T";
                    message.SetSingleBool(true);
                    break;
                case (byte)'F':
                    message.typeTag = ",F";
                    message.SetSingleBool(false);
                    break;
                default:
                    return false;
            }

            return true;
        }

        private OscPathInfo FindOrAddPath(ReadOnlySpan<byte> path, uint hash)
        {
            uint index = hash & (BucketCount - 1);
            while (true)
            {
                ref Bucket bucket = ref _buckets[index];
                if (bucket.Info == null) break;
                if (bucket.Hash == hash && path.SequenceEqual(bucket.Bytes)) return bucket.Info;
                index = (index + 1) & (BucketCount - 1);
            }

            if (_pathCount >= MaxPaths)
            {
                Array.Clear(_buckets, 0, _buckets.Length);
                _pathCount = 0;
                index = hash & (BucketCount - 1);
            }
            _pathCount++;
            byte[] bytes = path.ToArray();
            var info = new OscPathInfo(Encoding.UTF8.GetString(bytes));
            _buckets[index] = new Bucket { Hash = hash, Bytes = bytes, Info = info };
            return info;
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }
    }
}
