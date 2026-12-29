using Unity.Scripting.LifecycleManagement;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using HVR.Basis.Comms.OSC;
using HVR.Basis.Comms.OSC.Lyuma;
using UnityEngine;

namespace HVR.Basis.Comms
{
    [AutoStaticsCleanup]
    public static partial class BasisOscService
    {
        /// Every message, whatever its path. While anything listens to this, every message has to be converted: to listen to some paths
        /// only, use RegisterReceiver and UpdateSubscriptions instead.
        public static event Action<OscMessage> MessageReceived;

        private static readonly Dictionary<string, Action<OscMessage>> PathListeners = new Dictionary<string, Action<OscMessage>>(StringComparer.Ordinal);

        /// Like MessageReceived, for the messages of a single path.
        internal static void ListenToPath(string path, Action<OscMessage> listener)
        {
            lock (ReceiverLock)
            {
                PathListeners.TryGetValue(path, out Action<OscMessage> existing);
                PathListeners[path] = (existing - listener) + listener;
                RebuildDispatcherState_NoLock();
            }
        }

        /// Where the messages of one path go, for one state of the subscriptions.
        internal sealed class PathRoute
        {
            public object State;
            public Action<OscMessage> PathListener; // null if there is none
            public Action<OscMessage>[] Handlers;
            public Action<int, float>[] AddressHandlers;
            public bool IsAvatarScaling;
        }

        private sealed class ReceiverRegistration
        {
            public Action<OscMessage> Handler;
            public Action<int, float> AddressHandler;
            public bool ReceiveAll;
            public string[] ExactAddresses = Array.Empty<string>();
            public string[] PrefixAddresses = Array.Empty<string>();
        }

        private readonly struct PrefixRoute
        {
            public PrefixRoute(string prefix, EntityId[] ownerIds)
            {
                Prefix = prefix;
                OwnerIds = ownerIds;
            }

            public readonly string Prefix;
            public readonly EntityId[] OwnerIds;
        }

        [NoAutoStaticsCleanup]
        private sealed class DispatcherState
        {
            public static readonly DispatcherState Empty = new DispatcherState(
                new Dictionary<EntityId, Action<OscMessage>>(),
                new Dictionary<EntityId, Action<int, float>>(),
                new Dictionary<string, EntityId[]>(StringComparer.Ordinal),
                Array.Empty<PrefixRoute>(),
                Array.Empty<EntityId>(),
                new Dictionary<string, Action<OscMessage>>(StringComparer.Ordinal));

            public DispatcherState(
                Dictionary<EntityId, Action<OscMessage>> handlers,
                Dictionary<EntityId, Action<int, float>> addressHandlers,
                Dictionary<string, EntityId[]> exactRoutes,
                PrefixRoute[] prefixRoutes,
                EntityId[] receiveAllRoutes,
                Dictionary<string, Action<OscMessage>> pathListeners)
            {
                Handlers = handlers;
                AddressHandlers = addressHandlers;
                ExactRoutes = exactRoutes;
                PrefixRoutes = prefixRoutes;
                ReceiveAllRoutes = receiveAllRoutes;
                PathListeners = pathListeners;
                ResolvedPathCache = new ConcurrentDictionary<string, EntityId[]>(StringComparer.Ordinal);
            }

            public readonly Dictionary<EntityId, Action<OscMessage>> Handlers;
            public readonly Dictionary<EntityId, Action<int, float>> AddressHandlers;
            public readonly Dictionary<string, EntityId[]> ExactRoutes;
            public readonly PrefixRoute[] PrefixRoutes;
            public readonly EntityId[] ReceiveAllRoutes;
            public readonly Dictionary<string, Action<OscMessage>> PathListeners;
            public readonly ConcurrentDictionary<string, EntityId[]> ResolvedPathCache;

            public bool HasRoutes =>
                ReceiveAllRoutes.Length > 0 ||
                ExactRoutes.Count > 0 ||
                PrefixRoutes.Length > 0;
        }

        [NoAutoStaticsCleanup] private static readonly object ReceiverLock = new object();
        private static readonly Dictionary<EntityId, ReceiverRegistration> Receivers = new Dictionary<EntityId, ReceiverRegistration>();
        private static readonly ConcurrentDictionary<string, int> RawPathToAddressId = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        private static DispatcherState _dispatcherState = DispatcherState.Empty;

        public static void EnsureInitialized()
        {
            _ = OSCAcquisitionServer.SceneInstance;
            BasisOscAvatarScaling.EnsureInitialized();
        }

        public static void RegisterReceiver(EntityId ownerId, Action<OscMessage> handler)
        {
            lock (ReceiverLock)
            {
                if (!Receivers.TryGetValue(ownerId, out ReceiverRegistration registration))
                {
                    registration = new ReceiverRegistration();
                    Receivers[ownerId] = registration;
                }

                registration.Handler = handler;
                RebuildDispatcherState_NoLock();
            }
        }

        public static void RegisterAddressReceiver(EntityId ownerId, Action<int, float> handler)
        {
            lock (ReceiverLock)
            {
                if (!Receivers.TryGetValue(ownerId, out ReceiverRegistration registration))
                {
                    registration = new ReceiverRegistration();
                    Receivers[ownerId] = registration;
                }

                registration.AddressHandler = handler;
                RebuildDispatcherState_NoLock();
            }
        }

        public static void UnregisterReceiver(EntityId ownerId)
        {
            lock (ReceiverLock)
            {
                if (Receivers.TryGetValue(ownerId, out ReceiverRegistration registration))
                {
                    registration.Handler = null;
                    if (registration.AddressHandler == null)
                    {
                        Receivers.Remove(ownerId);
                    }

                    RebuildDispatcherState_NoLock();
                }
            }
        }

        public static void UnregisterAddressReceiver(EntityId ownerId)
        {
            lock (ReceiverLock)
            {
                if (Receivers.TryGetValue(ownerId, out ReceiverRegistration registration))
                {
                    registration.AddressHandler = null;
                    if (registration.Handler == null)
                    {
                        Receivers.Remove(ownerId);
                    }

                    RebuildDispatcherState_NoLock();
                }
            }
        }

        internal static void Publish(OscMessage message)
        {
            if (message == null)
            {
                return;
            }

            MessageReceived?.Invoke(message);
            if (Volatile.Read(ref _dispatcherState).PathListeners.TryGetValue(message.Path ?? string.Empty, out Action<OscMessage> pathListener)) pathListener(message);
            DispatchToSubscribers(message);
        }

        internal static void DispatchToSubscribers(OscMessage message)
        {
            if (message == null)
            {
                return;
            }

            DispatcherState snapshot = Volatile.Read(ref _dispatcherState);
            DeliverMessage(snapshot, message, MatchOwners(snapshot, message.Path ?? string.Empty));
        }

        internal static void SubmitRawMessages(List<SimpleOSC.OSCMessage> messages)
        {
            if (messages == null || messages.Count == 0)
            {
                return;
            }

            DispatcherState snapshot = Volatile.Read(ref _dispatcherState);
            bool hasAddressConsumers = snapshot.AddressHandlers.Count > 0;
            bool hasOscConsumers = snapshot.Handlers.Count > 0 || snapshot.PathListeners.Count > 0 || MessageReceived != null;
            if (!snapshot.HasRoutes && !hasAddressConsumers && !hasOscConsumers)
            {
                return;
            }

            if (hasAddressConsumers)
            {
                DispatchAddressValues(snapshot, messages);
            }

            if (!hasOscConsumers)
            {
                return;
            }

            DispatchRawMessages(snapshot, messages);
        }

        public static void PublishValue(string address, OscData value)
        {
            PublishValues(address, value == null ? Array.Empty<OscData>() : new[] { value });
        }

        public static void PublishValues(string address, OscData[] values)
        {
            OSCAcquisitionServer.SceneInstance?.PublishValues(address, values);
        }

        public static void UpdateSubscriptions(EntityId ownerId, bool receiveAll, IEnumerable<string> subscribedAddresses, IEnumerable<string> subscribedPrefixes)
        {
            string[] exactAddresses = ToSortedUniqueArray(subscribedAddresses);
            string[] prefixAddresses = ToSortedUniqueArray(subscribedPrefixes);

            lock (ReceiverLock)
            {
                if (!Receivers.TryGetValue(ownerId, out ReceiverRegistration registration))
                {
                    registration = new ReceiverRegistration();
                    Receivers[ownerId] = registration;
                }

                registration.ReceiveAll = receiveAll;
                registration.ExactAddresses = exactAddresses;
                registration.PrefixAddresses = prefixAddresses;
                RebuildDispatcherState_NoLock();
            }
            // (eventual consistency is acceptable) and this avoids a potential deadlock if the acquisition server needs to call back into this service while processing the subscription update.
            OSCAcquisitionServer.SceneInstance?.UpdateSubscriptions(ownerId, exactAddresses, prefixAddresses);
        }

        public static void UpdateSubscriptions(EntityId ownerId, IEnumerable<string> subscribedAddresses, IEnumerable<string> subscribedPrefixes)
        {
            UpdateSubscriptions(ownerId, false, subscribedAddresses, subscribedPrefixes);
        }

        public static void ClearSubscriptions(EntityId ownerId)
        {
            lock (ReceiverLock)
            {
                if (Receivers.TryGetValue(ownerId, out ReceiverRegistration registration))
                {
                    registration.ReceiveAll = false;
                    registration.ExactAddresses = Array.Empty<string>();
                    registration.PrefixAddresses = Array.Empty<string>();
                    RebuildDispatcherState_NoLock();
                }
            }

            OSCAcquisitionServer.SceneInstance?.ClearSubscriptions(ownerId);
        }

        private static void RebuildDispatcherState_NoLock()
        {
            Dictionary<EntityId, Action<OscMessage>> handlers = new Dictionary<EntityId, Action<OscMessage>>();
            Dictionary<EntityId, Action<int, float>> addressHandlers = new Dictionary<EntityId, Action<int, float>>();
            Dictionary<string, List<EntityId>> exactRouteLists = new Dictionary<string, List<EntityId>>(StringComparer.Ordinal);
            Dictionary<string, List<EntityId>> prefixRouteLists = new Dictionary<string, List<EntityId>>(StringComparer.Ordinal);
            List<EntityId> receiveAllOwners = new List<EntityId>();

            foreach (KeyValuePair<EntityId, ReceiverRegistration> pair in Receivers)
            {
                EntityId ownerId = pair.Key;
                ReceiverRegistration registration = pair.Value;
                bool hasMessageHandler = registration?.Handler != null;
                bool hasAddressHandler = registration?.AddressHandler != null;
                if (!hasMessageHandler && !hasAddressHandler)
                {
                    continue;
                }

                if (hasMessageHandler)
                {
                    handlers[ownerId] = registration.Handler;
                }

                if (hasAddressHandler)
                {
                    addressHandlers[ownerId] = registration.AddressHandler;
                }

                if (registration.ReceiveAll)
                {
                    receiveAllOwners.Add(ownerId);
                }

                AddOwnerToRoutes(exactRouteLists, registration.ExactAddresses, ownerId);
                AddOwnerToRoutes(prefixRouteLists, registration.PrefixAddresses, ownerId);
            }

            Dictionary<string, EntityId[]> exactRoutes = new Dictionary<string, EntityId[]>(exactRouteLists.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<EntityId>> pair in exactRouteLists)
            {
                exactRoutes[pair.Key] = pair.Value.ToArray();
            }

            PrefixRoute[] prefixRoutes = new PrefixRoute[prefixRouteLists.Count];
            int prefixIndex = 0;
            foreach (KeyValuePair<string, List<EntityId>> pair in prefixRouteLists)
            {
                prefixRoutes[prefixIndex++] = new PrefixRoute(pair.Key, pair.Value.ToArray());
            }

            Array.Sort(prefixRoutes, ComparePrefixRoutes);
            Volatile.Write(ref _dispatcherState, new DispatcherState(handlers, addressHandlers, exactRoutes, prefixRoutes, receiveAllOwners.ToArray(),
                new Dictionary<string, Action<OscMessage>>(PathListeners, StringComparer.Ordinal)));
        }

        private static int ComparePrefixRoutes(PrefixRoute left, PrefixRoute right)
        {
            return string.CompareOrdinal(left.Prefix, right.Prefix);
        }

        private static void AddOwnerToRoutes(Dictionary<string, List<EntityId>> routes, string[] paths, EntityId ownerId)
        {
            if (paths == null)
            {
                return;
            }

            int pathCount = paths.Length;
            for (int i = 0; i < pathCount; i++)
            {
                string path = paths[i];
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                if (!routes.TryGetValue(path, out List<EntityId> owners))
                {
                    owners = new List<EntityId>();
                    routes[path] = owners;
                }

                owners.Add(ownerId);
            }
        }

        private static string[] ToSortedUniqueArray(IEnumerable<string> paths)
        {
            if (paths == null)
            {
                return Array.Empty<string>();
            }

            HashSet<string> normalized = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                if (!string.IsNullOrEmpty(path))
                {
                    normalized.Add(path);
                }
            }

            string[] result = new string[normalized.Count];
            normalized.CopyTo(result);
            Array.Sort(result, StringComparer.Ordinal);
            return result;
        }

        private static EntityId[] MatchOwners(DispatcherState snapshot, string path)
        {
            if (snapshot == null || !snapshot.HasRoutes)
            {
                return Array.Empty<EntityId>();
            }

            if (snapshot.PrefixRoutes.Length == 0)
            {
                if (snapshot.ReceiveAllRoutes.Length == 0)
                {
                    return snapshot.ExactRoutes.TryGetValue(path, out EntityId[] exactOnlyOwners)
                        ? exactOnlyOwners
                        : Array.Empty<EntityId>();
                }

                if (snapshot.ExactRoutes.Count == 0)
                {
                    return snapshot.ReceiveAllRoutes;
                }
            }

            if (snapshot.ResolvedPathCache.TryGetValue(path, out EntityId[] cachedOwners))
            {
                return cachedOwners;
            }

            EntityId[] resolvedOwners = ResolveOwners(snapshot, path);
            return snapshot.ResolvedPathCache.GetOrAdd(path, resolvedOwners);
        }

        private static EntityId[] ResolveOwners(DispatcherState snapshot, string path)
        {
            EntityId[] matchesBuffer = null;
            int matchCount = 0;

            try
            {
                AddOwners(ref matchesBuffer, ref matchCount, snapshot.ReceiveAllRoutes);

                if (snapshot.ExactRoutes.TryGetValue(path, out EntityId[] exactOwners))
                {
                    AddOwners(ref matchesBuffer, ref matchCount, exactOwners);
                }

                PrefixRoute[] prefixRoutes = snapshot.PrefixRoutes;
                int prefixRouteCount = prefixRoutes.Length;
                for (int i = 0; i < prefixRouteCount; i++)
                {
                    PrefixRoute route = prefixRoutes[i];
                    if (path.StartsWith(route.Prefix, StringComparison.Ordinal))
                    {
                        AddOwners(ref matchesBuffer, ref matchCount, route.OwnerIds);
                    }
                }

                if (matchCount == 0)
                {
                    return Array.Empty<EntityId>();
                }

                EntityId[] resolvedOwners = new EntityId[matchCount];
                Array.Copy(matchesBuffer, 0, resolvedOwners, 0, matchCount);
                return resolvedOwners;
            }
            finally
            {
                if (matchesBuffer != null)
                {
                    ArrayPool<EntityId>.Shared.Return(matchesBuffer, false);
                }
            }
        }

        private static void AddOwners(ref EntityId[] matchesBuffer, ref int matchCount, EntityId[] owners)
        {
            if (owners == null || owners.Length == 0)
            {
                return;
            }

            int ownerCount = owners.Length;
            EnsureMatchCapacity(ref matchesBuffer, matchCount, matchCount + ownerCount);
            for (int ownerIndex = 0; ownerIndex < ownerCount; ownerIndex++)
            {
                EntityId ownerId = owners[ownerIndex];
                bool alreadyAdded = false;
                for (int matchIndex = 0; matchIndex < matchCount; matchIndex++)
                {
                    if (matchesBuffer[matchIndex].Equals(ownerId))
                    {
                        alreadyAdded = true;
                        break;
                    }
                }

                if (!alreadyAdded)
                {
                    matchesBuffer[matchCount++] = ownerId;
                }
            }
        }

        private static void EnsureMatchCapacity(ref EntityId[] matchesBuffer, int matchCount, int requiredCapacity)
        {
            if (matchesBuffer == null)
            {
                matchesBuffer = ArrayPool<EntityId>.Shared.Rent(Math.Max(requiredCapacity, 4));
                return;
            }

            if (matchesBuffer.Length >= requiredCapacity)
            {
                return;
            }

            int expandedCapacity = Math.Max(requiredCapacity, matchesBuffer.Length * 2);
            EntityId[] expandedBuffer = ArrayPool<EntityId>.Shared.Rent(expandedCapacity);
            Array.Copy(matchesBuffer, 0, expandedBuffer, 0, matchCount);
            ArrayPool<EntityId>.Shared.Return(matchesBuffer, false);
            matchesBuffer = expandedBuffer;
        }

        private static void DispatchRawMessages(DispatcherState snapshot, List<SimpleOSC.OSCMessage> messages)
        {
            int messageCount = messages.Count;
            for (int messageIndex = 0; messageIndex < messageCount; messageIndex++)
            {
                SimpleOSC.OSCMessage rawMessage = messages[messageIndex];
                PathRoute route = RouteOf(snapshot, rawMessage);
                bool hasGlobalListeners = MessageReceived != null || route.PathListener != null;
                if (route.Handlers.Length == 0 && !hasGlobalListeners)
                {
                    continue;
                }

                OscMessage convertedMessage;
                try
                {
                    convertedMessage = OscMessage.FromRaw(rawMessage);
                    if (hasGlobalListeners)
                    {
                        MessageReceived?.Invoke(convertedMessage);
                        route.PathListener?.Invoke(convertedMessage);
                    }
                }
                catch (Exception e)
                {
                    BasisDebug.LogWarning($"Failed to convert inbound OSC message {rawMessage.path} ({e.Message})", BasisDebug.LogTag.LocalNetwork);
                    continue;
                }

                foreach (Action<OscMessage> handler in route.Handlers)
                {
                    handler(convertedMessage);
                }
            }
        }

        /// The route of the path of this message. It is kept with the path, for messages that come from the decoder.
        private static PathRoute RouteOf(DispatcherState snapshot, in SimpleOSC.OSCMessage message)
        {
            OscPathInfo info = message.PathInfo;
            if (info == null) return MakeRoute(snapshot, message.path ?? string.Empty);
            if (info.Route == null || !ReferenceEquals(info.Route.State, snapshot)) info.Route = MakeRoute(snapshot, info.Path);
            return info.Route;
        }

        private static PathRoute MakeRoute(DispatcherState snapshot, string path)
        {
            List<Action<OscMessage>> handlers = null;
            List<Action<int, float>> addressHandlers = null;
            foreach (EntityId ownerId in ResolveOwners(snapshot, path))
            {
                if (snapshot.Handlers.TryGetValue(ownerId, out Action<OscMessage> handler) && handler != null)
                {
                    (handlers ??= new List<Action<OscMessage>>()).Add(handler);
                }
                if (snapshot.AddressHandlers.TryGetValue(ownerId, out Action<int, float> addressHandler) && addressHandler != null)
                {
                    (addressHandlers ??= new List<Action<int, float>>()).Add(addressHandler);
                }
            }

            snapshot.PathListeners.TryGetValue(path, out Action<OscMessage> pathListener);
            return new PathRoute
            {
                State = snapshot,
                PathListener = pathListener,
                Handlers = handlers?.ToArray() ?? Array.Empty<Action<OscMessage>>(),
                AddressHandlers = addressHandlers?.ToArray() ?? Array.Empty<Action<int, float>>(),
                IsAvatarScaling = BasisOscAvatarScaling.IsAvatarScalingAddress(path),
            };
        }

        private static void DeliverMessage(DispatcherState currentState, OscMessage message, EntityId[] matchedOwners)
        {
            if (currentState == null || matchedOwners == null || matchedOwners.Length == 0)
            {
                return;
            }

            int matchedOwnerCount = matchedOwners.Length;
            for (int ownerIndex = 0; ownerIndex < matchedOwnerCount; ownerIndex++)
            {
                if (currentState.Handlers.TryGetValue(matchedOwners[ownerIndex], out Action<OscMessage> handler) && handler != null)
                {
                    handler(message);
                }
            }
        }

        private static void DispatchAddressValues(DispatcherState snapshot, List<SimpleOSC.OSCMessage> messages)
        {
            int messageCount = messages.Count;
            for (int messageIndex = 0; messageIndex < messageCount; messageIndex++)
            {
                SimpleOSC.OSCMessage rawMessage = messages[messageIndex];
                PathRoute route = RouteOf(snapshot, rawMessage);
                // The avatar scaling addresses are not values of the avatar.
                if (route.AddressHandlers.Length == 0 || route.IsAvatarScaling || !rawMessage.TryGetFirstFloat(out float value))
                {
                    continue;
                }

                int addressId = AddressIdOf(rawMessage);
                foreach (Action<int, float> addressHandler in route.AddressHandlers)
                {
                    addressHandler(addressId, value);
                }
            }
        }

        private static int AddressIdOf(in SimpleOSC.OSCMessage message)
        {
            OscPathInfo info = message.PathInfo;
            if (info == null) return ResolveAddressId(message.path ?? string.Empty);
            if (info.AddressId == 0) info.AddressId = HVRAddress.AddressToId(info.NormalizedPath);
            return info.AddressId;
        }

        private static int ResolveAddressId(string rawPath)
        {
            if (RawPathToAddressId.TryGetValue(rawPath, out int addressId))
            {
                return addressId;
            }

            addressId = HVRAddress.AddressToId(OscPathInfo.Normalize(rawPath));
            RawPathToAddressId.TryAdd(rawPath, addressId);
            return addressId;
        }
    }
}
