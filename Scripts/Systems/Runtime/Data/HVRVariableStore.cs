using System;
using System.Collections.Generic;

namespace HVR.Basis.Comms
{
    public class HVRVariableStore
    {
        public delegate void AddressUpdated(int addressId, float value);

        internal readonly Dictionary<int, ListenerState> _addressIdToListenerState = new();

        /// Changes whenever something starts or stops listening to an address.
        internal int ListenersVersion { get; private set; }

        public void Submit(int addressId, float value)
        {
            if (addressId == 0) throw new IndexOutOfRangeException("Address cannot be zero, this may indicate an initialization issue.");
            if (float.IsNaN(value)) return; // It can come from OSC or from other users, and would spread to everything calculated from it.

            if (_addressIdToListenerState.TryGetValue(addressId, out var listenerState))
            {
                if (global::Basis.Scripts.Networking.NetworkedAvatar.BasisAdditionalDataDebugCapture.Capture)
                {
                    System.Threading.Interlocked.Increment(ref global::Basis.Scripts.Networking.NetworkedAvatar.BasisAdditionalDataDebugCapture.HvrStoreSubmits);
                }
                listenerState.value = value;
                listenerState.Invoke(addressId, value);
            }
            else if (global::Basis.Scripts.Networking.NetworkedAvatar.BasisAdditionalDataDebugCapture.Capture)
            {
                System.Threading.Interlocked.Increment(ref global::Basis.Scripts.Networking.NetworkedAvatar.BasisAdditionalDataDebugCapture.HvrStoreSubmitsNoListener);
            }
        }

        public void SubmitOrDefineDefaultValue(int addressId, float value)
        {
            if (addressId == 0) throw new IndexOutOfRangeException("Address cannot be zero, this may indicate an initialization issue.");
            if (float.IsNaN(value)) return; // It can come from OSC or from other users, and would spread to everything calculated from it.

            if (_addressIdToListenerState.TryGetValue(addressId, out var listenerState))
            {
                listenerState.value = value;
                listenerState.Invoke(addressId, value);
            }
            else
            {
                _addressIdToListenerState.Add(addressId, new ListenerState
                {
                    value = value
                });
            }
        }

        public void RegisterAddresses(int[] addressIds, AddressUpdated onAddressUpdated)
        {
            ListenersVersion++;
            foreach (var addressId in addressIds)
            {
                _addressIdToListenerState.TryAdd(addressId, new ListenerState());

                var listenerState = _addressIdToListenerState[addressId];
                listenerState.OnAddressUpdated -= onAddressUpdated;
                listenerState.OnAddressUpdated += onAddressUpdated;
            }
        }

        public void UnregisterAddresses(int[] addressIds, AddressUpdated onAddressUpdated)
        {
            ListenersVersion++;
            foreach (var addressId in addressIds)
            {
                if (_addressIdToListenerState.TryGetValue(addressId, out var listenerState))
                {
                    listenerState.OnAddressUpdated -= onAddressUpdated;
                }
            }
        }

        internal int GetListenersCount(int addressId)
        {
            return _addressIdToListenerState.TryGetValue(addressId, out var listenerState) ? listenerState.GetListenersCount() : 0;
        }

        public float GetValue(int addressId)
        {
            if (_addressIdToListenerState.TryGetValue(addressId, out var listenerState))
            {
                return listenerState.value;
            }

            return 0f;
        }

        /// It stays the same for as long as this store exists. Null if nothing uses that address yet.
        internal ListenerState FindState(int addressId) => _addressIdToListenerState.TryGetValue(addressId, out var listenerState) ? listenerState : null;

        internal class ListenerState
        {
            internal event AddressUpdated OnAddressUpdated;
            internal float value;

            public void Invoke(int address, float value) => OnAddressUpdated?.Invoke(address, value);
            internal int GetListenersCount() => OnAddressUpdated?.GetInvocationList().Length ?? 0;
        }
    }
}
