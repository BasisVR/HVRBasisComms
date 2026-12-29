using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.BasisSdk.Players;
using Basis.Scripts.Networking;
using Basis.Scripts.Networking.Receivers;
using HVR.Basis.Comms;
using HVR.Basis.Comms.HVRUtility;
using HVR.Basis.Comms.OSC;
using HVR.Osushi;
using UnityEngine;

namespace HVR.Vixxy
{
    /// There is one instance of this **per avatar** or **per world object**.
    [DefaultExecutionOrder(-10)] // FIXME: acquisitionService can be null if the dependents become awake before this
    [AddComponentMenu("HVR.Basis/Comms/HVRVixxyOrchestrator")]
    public class HVRVixxyOrchestrator : MonoBehaviour
    {
        [SerializeField] public Transform context; // Can be null. If it is null, the orchestrator *is* the context.
        [System.NonSerialized] public HVRVariableStore VariableStore;

        private readonly HashSet<IHVRVixxyActuator> _actuatorsWithFiltersToCheckThisTick = new();
        private readonly HashSet<IHVRVixxyActuator> _actuatorsToUpdateThisTick = new();
        // Kept apart from the above: conditions are evaluated even on the ticks that this orchestrator skips, and the actuators which
        // wait for the next tick must keep waiting. PassAddressUpdated would not schedule them a second time.
        private readonly HashSet<IHVRVixxyActuator> _actuatorsChangedByConditions = new();
        private bool _anythingNeedsUpdating;

        private readonly List<HVRVixxyAggregatorCalculation> _aggregators = new(); // In the order they were registered, which is that of the hierarchy
        private readonly List<HVRVixxyAggregatorCalculation> _aggregatorsInOrder = new(); // Each comes after the ones it depends on
        private bool _aggregatorOrderNeedsUpdating;
        private bool _anyAggregatorNeedsUpdating;
        private int _listenersVersionOfAggregatorUse;
        private readonly Dictionary<int, HashSet<IHVRVixxyActuator>> _addressIdToActuators = new();
        // Priority of each control in this context: depth-first (pre-order) index in the hierarchy, the order of the Hierarchy window; earliest wins (lower is higher priority).
        private readonly Dictionary<HVRVixxyControl, int> _controlPriority = new();

        private readonly HashSet<int> _addressesPassedSinceLastSimulate = new();

        private readonly HashSet<HVRComponentCondition> _componentConditions = new();

        internal readonly List<HVRVixxyToBeNetworked> _toBeNetworked = new();
        private bool _needsReevaluateSystemAddresses;
        private bool _oscAddressesNeedUpdating = true;
        private bool _hasOscAddresses;

        // Basis-specific
        private HVRBasisBuiltInAddresses _builtInAddressesNullable;
        private HashSet<int> _measurementAddressIds;
        private HashSet<int> _computedAddressIds;

        /// Contrary to AcquisitionService, which only references data pertaining to the local user, implicit addresses can refer to data
        /// coming from other users to drive that the avatar of that user.
        public delegate void ImplicitAddressUpdated(float value);

        public Transform Context()
        {
            return context != null ? context : transform;
        }

        public void PassAddressUpdated(int addressId)
        {
            // This cannot be cached outside of this lambda (unless we're smart about it),
            // as new actuators may be added.
            // Might need to add a baking phase so that we don't do a string lookup every time
            // (consider switching to an int lookup).

            // In AcquisitionService, acquisition events are raised as soon as the data arrives.
            // We don't want to process that new data when it arrives, instead we want to process
            // only after all data has arrived for that frame, all at once.

            // FIXME: AcquisitionService "OnAddressUpdated" fires when ANY data is received on that line.
            // The value may have not changed. We need to track it so that we don't send unnecessarily update actuators,
            // like that of face tracking.
            // OR, modify AcquisitionService to have OnAddressValueChanged.

            if (!_addressesPassedSinceLastSimulate.Add(addressId))
            {
                return;
            }

            // Iterated as a concrete HashSet: this fires per changed address per frame, and going
            // through IEnumerable boxes the set's struct enumerator to the heap each time.
            if (_addressIdToActuators.TryGetValue(addressId, out var actuators))
            {
                foreach (var actuator in actuators)
                {
                    if (actuator.HasFilters())
                    {
                        _actuatorsWithFiltersToCheckThisTick.Add(actuator);
                    }
                    else
                    {
                        _actuatorsToUpdateThisTick.Add(actuator);
                    }
                }
            }
            _anythingNeedsUpdating = true;
        }

        private void OnEnable() => HVRCommsUpdateDriver.Register(this);
        private void OnDisable() => HVRCommsUpdateDriver.Unregister(this);

        // Distance gating for remote avatars, riding the same LOD cadence the pose path uses
        // (SMModuleDistanceBasedReductions.PoseSkipByLod — all zeros until the user engages the
        // distance-reduction setting, so this is inert by default). Skipped ticks lose nothing:
        // address updates keep accumulating in the pending sets, which are latest-wins, so the
        // next tick actuates once with the newest values. Wearer and world-object orchestrators
        // never gate.
        private bool _avatarProbed;
        private bool _neverGate;
        private BasisAvatar _avatarOrNull;
        private BasisRemotePlayer _remotePlayerOrNull;
        private int _lodSkipCounter;

        private bool ShouldSkipThisTick()
        {
            if (_neverGate) return false;
            if (_avatarProbed == false)
            {
                _avatarProbed = true;
                _avatarOrNull = HVRCommsUtil.GetAvatar(this);
                if (_avatarOrNull == null || _avatarOrNull.IsOwnedLocally)
                {
                    _neverGate = true;
                    return false;
                }
            }
            if (_remotePlayerOrNull == null)
            {
                // The avatar→player mapping may not exist yet during join; tick normally and
                // keep trying — a dictionary lookup per attempt.
                if (BasisNetworkPlayers.AvatarToPlayer(_avatarOrNull, out _, out var netPlayer)
                    && netPlayer is BasisNetworkReceiver receiver)
                {
                    _remotePlayerOrNull = receiver.RemotePlayer;
                }
                if (_remotePlayerOrNull == null) return false;
            }

            if (_lodSkipCounter > 0)
            {
                _lodSkipCounter--;
                return true;
            }
            int lod = Mathf.Clamp(_remotePlayerOrNull.CurrentLodLevel, 0, 3);
            _lodSkipCounter = SMModuleDistanceBasedReductions.PoseSkipByLod[lod];
            return false;
        }

        private readonly HashSet<int> L_systemAddresses = new(); // is field due to PR guidelines
        internal void SimulateTick()
        {
            if (_oscAddressesNeedUpdating) UpdateOscAddresses();
            if (MayAggregatorUseHaveChanged()) PassAggregatorChanged();
            if (!_anythingNeedsUpdating && !_needsReevaluateSystemAddresses && _actuatorsToUpdateThisTick.Count == 0) return;
            if (ShouldSkipThisTick()) return;

            UpdateAggregatorOrderAndUse(); // This may change which system addresses are needed
            if (_needsReevaluateSystemAddresses)
            {
                var systemAddresses = L_systemAddresses;
                systemAddresses.Clear();
                foreach (var addressId in _addressIdToActuators.Keys)
                {
                    if (HVRAddress.IsSystemAddressId(addressId)) systemAddresses.Add(addressId);
                }
                foreach (var aggregator in _aggregators)
                {
                    if (!aggregator.IsUsed) continue;
                    foreach (var addressId in aggregator.InputIds)
                    {
                        if (HVRAddress.IsSystemAddressId(addressId)) systemAddresses.Add(addressId);
                    }
                }

                if (systemAddresses.Count > 0 && _builtInAddressesNullable == null)
                {
                    _builtInAddressesNullable = new HVRBasisBuiltInAddresses(HVRCommsUtil.GetComms(this), HVRCommsUtil.GetAvatar(this).IsOwnedLocally);
                }
                if (_builtInAddressesNullable != null)
                {
                    _builtInAddressesNullable.DeclareAllRequired(systemAddresses);
                }
                _needsReevaluateSystemAddresses = false;
            }
            Simulate();
            Apply();
        }

        private readonly HashSet<IHVRVixxyActuator> L_actuatorsWithFiltersToCheckNextTick = new(); // is field due to PR guidelines
        /// Calculate aggregators and filters. This may be jobified in the future.
        public void Simulate()
        {
            if (!_anythingNeedsUpdating) return;
            _addressesPassedSinceLastSimulate.Clear();

            if (_anyAggregatorNeedsUpdating)
            {
                SimulateAggregators();
                // The results went through PassAddressUpdated. What is submitted from now on is for the next tick, and must not be ignored.
                _addressesPassedSinceLastSimulate.Clear();
            }

            if (_actuatorsWithFiltersToCheckThisTick.Count > 0)
            {
                L_actuatorsWithFiltersToCheckNextTick.Clear();
                var deltaTime = Time.deltaTime;

                foreach (var actuator in _actuatorsWithFiltersToCheckThisTick)
                {
                    var filterResult = actuator.ApplyFilters(deltaTime);
                    if (filterResult.filterNeedsCheckNextTick)
                    {
                        L_actuatorsWithFiltersToCheckNextTick.Add(actuator);
                    }
                    if (filterResult.actuatorNeedsUpdate)
                    {
                        _actuatorsToUpdateThisTick.Add(actuator);
                    }
                }

                _actuatorsWithFiltersToCheckThisTick.Clear();
                foreach (var actuator in L_actuatorsWithFiltersToCheckNextTick)
                {
                    _actuatorsWithFiltersToCheckThisTick.Add(actuator);
                }
            }

            _anythingNeedsUpdating = _anyAggregatorNeedsUpdating || _actuatorsWithFiltersToCheckThisTick.Count > 0;

            // TODO: Calculating the effective lerp value of an Actuator should probably be done in this step.
        }

        private bool MayAggregatorUseHaveChanged()
        {
            return _aggregators.Count > 0 && (_aggregatorOrderNeedsUpdating || VariableStore.ListenersVersion != _listenersVersionOfAggregatorUse);
        }

        private void UpdateAggregatorOrderAndUse()
        {
            if (!MayAggregatorUseHaveChanged()) return;
            if (_aggregatorOrderNeedsUpdating) SortAggregators();
            FindUsedAggregators();
        }

        /// An aggregator is used when anything other than an aggregator listens to its result, or when an aggregator which is used needs it.
        private void FindUsedAggregators()
        {
            _listenersVersionOfAggregatorUse = VariableStore.ListenersVersion;

            // Aggregators listen to their inputs, and to their own output.
            var aggregatorsListening = new Dictionary<int, int>();
            foreach (var aggregator in _aggregators)
            {
                foreach (var addressId in new HashSet<int>(aggregator.InputIds) { aggregator.OutputId })
                {
                    aggregatorsListening.TryGetValue(addressId, out var count);
                    aggregatorsListening[addressId] = count + 1;
                }
            }

            var neededByAggregators = new HashSet<int>();
            var used = new HashSet<HVRVixxyAggregatorCalculation>();
            // From last to first: the ones which need a result come after the one which computes it.
            for (var i = _aggregatorsInOrder.Count - 1; i >= 0; i--)
            {
                var aggregator = _aggregatorsInOrder[i];
                var outputId = aggregator.OutputId;
                if (!neededByAggregators.Contains(outputId) && VariableStore.GetListenersCount(outputId) <= aggregatorsListening[outputId]) continue;
                used.Add(aggregator);
                foreach (var inputId in aggregator.InputIds) neededByAggregators.Add(inputId);
            }

            foreach (var aggregator in _aggregators)
            {
                var isUsed = used.Contains(aggregator);
                if (aggregator.IsUsed == isUsed) continue;
                aggregator.IsUsed = isUsed;
                NeedSystemAddressesOf(aggregator);
                // The inputs may have changed while it was not used.
                if (isUsed && aggregator.NeedsUpdate) PassAggregatorChanged();
            }
        }

        /// Computes the aggregators of which an input changed, once each. The ones that nothing uses are left out. They are in order of dependency, so a result which is the input of
        /// other aggregators reaches them in the same tick.
        private void SimulateAggregators()
        {
            UpdateAggregatorOrderAndUse();

            foreach (var aggregator in _aggregatorsInOrder)
            {
                // Submitting tells the aggregators and actuators which use the result, and any other component listening to that address.
                if (aggregator.IsUsed && aggregator.NeedsUpdate && aggregator.TryUpdate()) VariableStore.Submit(aggregator.OutputId, aggregator.Result);
            }

            // Only true if one of them had its result changed by something else in the meantime.
            _anyAggregatorNeedsUpdating = false;
            foreach (var aggregator in _aggregatorsInOrder)
            {
                if (aggregator.IsUsed && aggregator.NeedsUpdate) _anyAggregatorNeedsUpdating = true;
            }
        }

        private void SortAggregators()
        {
            _aggregatorOrderNeedsUpdating = false;

            var loops = new List<HVRVixxyAggregatorCalculation>();
            var sameOutputs = new List<HVRVixxyAggregatorCalculation>();
            HVRVixxyAggregatorOrder.Sort(_aggregators, _aggregatorsInOrder, loops, sameOutputs);

            foreach (var aggregator in _aggregatorsInOrder)
            {
                if (!aggregator.IsRefused) continue;
                aggregator.IsRefused = false;
                aggregator.SendResultAgain();
            }
            Refuse(loops, "their inputs depend on their own result, or on such a loop");
            Refuse(sameOutputs, "another one already has the same output address");
        }

        private static void Refuse(List<HVRVixxyAggregatorCalculation> refused, string reason)
        {
            var names = new List<string>();
            foreach (var aggregator in refused)
            {
                aggregator.IsRefused = true;
                if (aggregator.RefusalLogged) continue;
                aggregator.RefusalLogged = true;
                names.Add(aggregator.name);
            }
            if (names.Count > 0) HVRLogging.StateError($"These calculated values are ignored, because {reason}: {string.Join(", ", names)}");
        }

        /// A failing actuator is logged once, not on every update.
        private bool _actuatorFailureLogged;

        /// Runs the actuators that need it. They set their layers in BasisLayeredControl, which applies them right after this (see HVRCommsUpdateDriver).
        public void Apply() => ActuateAll(_actuatorsToUpdateThisTick);

        private void ActuateAll(HashSet<IHVRVixxyActuator> actuators)
        {
            if (actuators.Count > 0)
            {
                foreach (var actuator in actuators)
                {
                    try
                    {
                        actuator.Actuate();
                    }
                    catch (System.Exception ex)
                    {
                        // One failing actuator must not prevent the others from running.
                        if (_actuatorFailureLogged) continue;
                        _actuatorFailureLogged = true;
                        HVRLogging.StateError($"A Vixxy actuator failed: {ex}");
                    }
                }

                actuators.Clear();
            }
        }

        /// Called when a component condition changed the value of an actuator: it runs at the end of EvaluateComponentConditions, or on the
        /// next tick if it has filters.
        public void PassActuatorChanged(IHVRVixxyActuator actuator)
        {
            if (actuator.HasFilters())
            {
                _actuatorsWithFiltersToCheckThisTick.Add(actuator);
                _anythingNeedsUpdating = true;
            }
            else
            {
                _actuatorsChangedByConditions.Add(actuator);
            }
        }

        /// A failing condition is logged once, not on every frame (see HVRCommsUpdateDriver).
        [System.NonSerialized] internal bool componentConditionFailureLogged;

        internal void RegisterComponentCondition(HVRComponentCondition componentCondition)
        {
            componentCondition.BuildPriorities();
            _componentConditions.Add(componentCondition);
            // A control that registers late still gets the current result.
            componentCondition.ResetNotification();
        }

        internal void UnregisterComponentCondition(HVRComponentCondition componentCondition)
        {
            // Another control on the same GameObject may still listen to it.
            if (componentCondition != null && componentCondition.HasListeners) return;
            _componentConditions.Remove(componentCondition);
        }

        /// Evaluates the component conditions.
        /// Must run after BasisLayeredControl applied the layers, as the conditions read the visibility of objects.
        /// The controls whose value changes are actuated right away, unless they have filters (those continue on the next tick).
        /// Returns true if any control was actuated: the caller then applies BasisLayeredControl again and calls this again.
        internal bool EvaluateComponentConditions()
        {
            // Checked every frame, not only after this orchestrator actuated something: the watched objects can also be shown or hidden
            // by another avatar's or the scene's controls, by a parent being toggled, or by any other script. Only changes are notified.
            if (_componentConditions.Count == 0) return false;

            foreach (var componentCondition in _componentConditions)
            {
                if (componentCondition == null) continue;
                componentCondition.Evaluate();
            }

            if (_actuatorsChangedByConditions.Count == 0) return false;
            ActuateAll(_actuatorsChangedByConditions);
            return true;
        }

        public HVRActuatorRegistrationToken RegisterActuator(int addressId, IHVRVixxyActuator actuator, ImplicitAddressUpdated implicitAddressUpdatedFn)
        {
            if (_addressIdToActuators.TryGetValue(addressId, out var existingActuators))
            {
                existingActuators.Add(actuator);
            }
            else
            {
                var newActuators = new HashSet<IHVRVixxyActuator> { actuator };
                _addressIdToActuators.Add(addressId, newActuators);
            }

            PassOscAddressesChanged();

            // When an actuator is added, it is scheduled to be updated for initialization purposes.
            _anythingNeedsUpdating = true;
            _addressesPassedSinceLastSimulate.Remove(addressId);
            _actuatorsToUpdateThisTick.Add(actuator);

            HVRVariableStore.AddressUpdated addressUpdatedFn = (_, value) => implicitAddressUpdatedFn.Invoke(value);
            VariableStore.RegisterAddresses(new [] { addressId }, addressUpdatedFn);

            if (HVRAddress.IsSystemAddressId(addressId))
            {
                _needsReevaluateSystemAddresses = true;
            }

            // It may have been computed before that actuator was there.
            foreach (var aggregator in _aggregators)
            {
                if (aggregator.OutputId == addressId) aggregator.SendResultAgain();
            }

            return new HVRActuatorRegistrationToken
            {
                registeredAddressId = addressId,
                registeredCallback = addressUpdatedFn,
                registeredActuator = actuator,
                initialValue = VariableStore.GetValue(addressId)
            };
        }

        public void UnregisterActuator(HVRActuatorRegistrationToken actuatorRegistrationToken)
        {
            if (_addressIdToActuators.TryGetValue(actuatorRegistrationToken.registeredAddressId, out var existingActuator))
            {
                existingActuator.Remove(actuatorRegistrationToken.registeredActuator);
                if (existingActuator.Count == 0)
                {
                    _addressIdToActuators.Remove(actuatorRegistrationToken.registeredAddressId);
                }
            }

            PassOscAddressesChanged();
            VariableStore.UnregisterAddresses(new []{ actuatorRegistrationToken.registeredAddressId }, actuatorRegistrationToken.registeredCallback);

            if (HVRAddress.IsSystemAddressId(actuatorRegistrationToken.registeredAddressId))
            {
                _needsReevaluateSystemAddresses = true;
            }
        }

        internal void RegisterAggregator(HVRVixxyAggregatorCalculation aggregator)
        {
            _aggregators.Add(aggregator);
            _aggregatorOrderNeedsUpdating = true;
            PassAggregatorChanged();
            PassOscAddressesChanged();

            VariableStore.RegisterAddresses(aggregator.InputIds, aggregator.OnAddressUpdated);
            VariableStore.RegisterAddresses(new[] { aggregator.OutputId }, aggregator.OnAddressUpdated);
            NeedSystemAddressesOf(aggregator);
        }

        internal void UnregisterAggregator(HVRVixxyAggregatorCalculation aggregator)
        {
            if (!_aggregators.Remove(aggregator)) return;
            _aggregatorsInOrder.Remove(aggregator);
            _aggregatorOrderNeedsUpdating = true;
            PassAggregatorChanged(); // One that was refused may not be anymore
            PassOscAddressesChanged();

            var isStillComputed = false;
            foreach (var other in _aggregators) isStillComputed |= other.OutputId == aggregator.OutputId;
            if (!isStillComputed) _computedAddressIds.Remove(aggregator.OutputId);

            StopListening(aggregator);
            NeedSystemAddressesOf(aggregator);
        }

        private void StopListening(HVRVixxyAggregatorCalculation aggregator)
        {
            VariableStore.UnregisterAddresses(aggregator.InputIds, aggregator.OnAddressUpdated);
            VariableStore.UnregisterAddresses(new[] { aggregator.OutputId }, aggregator.OnAddressUpdated);
        }

        private void NeedSystemAddressesOf(HVRVixxyAggregatorCalculation aggregator)
        {
            foreach (var addressId in aggregator.InputIds)
            {
                if (HVRAddress.IsSystemAddressId(addressId)) _needsReevaluateSystemAddresses = true;
            }
        }

        /// What is shown in OSCQuery is updated on the next tick.
        internal void PassOscAddressesChanged() => _oscAddressesNeedUpdating = true;

        /// Shows the addresses which are meant to be set from outside of the avatar in OSCQuery, so that other programs can find them.
        private void UpdateOscAddresses()
        {
            _oscAddressesNeedUpdating = false;
            var inputs = IsReceivingOsc() ? FindOscAddresses() : null;
            var hasAny = inputs != null && inputs.Count > 0;
            if (!hasAny && !_hasOscAddresses) return;

            _hasOscAddresses = hasAny;
            OSCAcquisitionServer.SetAvatarAddresses(gameObject.GetEntityId(), inputs);
        }

        private bool IsReceivingOsc()
        {
            if (context == null) return false; // Not on an avatar
            foreach (var acquisition in context.GetComponentsInChildren<OSCAcquisition>(true))
            {
                if (acquisition.IsReceiving) return true;
            }
            return false;
        }

        private Dictionary<string, OsushiInput> FindOscAddresses()
        {
            // The addresses are not always readable, such as the generated ones.
            var descriptions = new Dictionary<int, string>();
            foreach (var menuItem in context.GetComponentsInChildren<HVRVixxyMenuItem>(true))
            {
                if (!menuItem.TryResolveActualControl(out var control) || !control.IsInitialized) continue;
                var title = menuItem.ResolveTitleOfAllChoices(control);
                if (title != null) descriptions.TryAdd(control.AddressId, title);
            }

            var inputs = new Dictionary<string, OsushiInput>();
            foreach (var pair in _addressIdToActuators)
            {
                if (HVRAddress.IsSystemAddressId(pair.Key) || IsMeasurementAddress(pair.Key) || IsComputedAddress(pair.Key)) continue;
                foreach (var actuator in pair.Value)
                {
                    if (actuator is HVRVixxyControl control) Add(pair.Key, control.MinimumValue, control.MaximumValue);
                }
            }
            foreach (var aggregator in _aggregators)
            {
                for (var i = 0; i < aggregator.InputIds.Length; i++)
                {
                    if (aggregator.IsExternalInput(i, out var min, out var max)) Add(aggregator.InputIds[i], min, max);
                }
            }
            return inputs;

            void Add(int addressId, float min, float max)
            {
                if (!OscPathInfo.TryGetPathOf(HVRAddress.ResolveKnownAddressFromId(addressId), out var path)) return;
                descriptions.TryGetValue(addressId, out var description);
                var input = new OsushiInput { Range = new OsushiRange { MIN = min, MAX = max }, Description = description, Current = VariableStore.FindState(addressId) };
                inputs[path] = inputs.TryGetValue(path, out var other) ? other.Including(input) : input;
            }
        }

        /// Called when an input of an aggregator changed: it is computed on the next tick.
        internal void PassAggregatorChanged()
        {
            _anyAggregatorNeedsUpdating = true;
            _anythingNeedsUpdating = true;
        }

        /// Priority of a control among the controls of this context, as a layer priority for BasisLayeredControl: its index in a
        /// depth-first walk of the hierarchy, in the order of the Hierarchy window from top to bottom (several controls on one object: component order). Lower is higher priority, so the
        /// earliest control in the hierarchy wins. Controls outside the walk get the lowest priority.
        /// Toggles and property changes with an opacity below 1 (high priority) are above all the ones with all opacities at 1 (normal priority),
        /// whatever their place in the hierarchy; see HVRVixxyControl.RegisterLayers. This overload gives the normal priority.
        public int GetControlPriority(HVRVixxyControl control) => GetControlPriority(control, false);

        public int GetControlPriority(HVRVixxyControl control, bool highPriority)
        {
            if (!_controlPriority.ContainsKey(control)) RebuildControlPriorities();
            if (!_controlPriority.TryGetValue(control, out var priority)) return int.MaxValue / 2;
            return highPriority ? priority : priority + NormalPriorityOffset;
        }

        /// Added to the priority number (so it lowers the priority) of what has normal priority. Larger than any number of controls.
        private const int NormalPriorityOffset = 1 << 20;

        /// Priority of the blendshapes moved by face tracking: above the controls that have all opacities at 1, and below the ones that
        /// were given an opacity below 1, so that a control can blend an expression over a tracked face.
        internal const int FaceTrackingPriority = NormalPriorityOffset - 1;

        private void RebuildControlPriorities()
        {
            _controlPriority.Clear();
            var index = 0;
            var controls = new List<HVRVixxyControl>();
            if (context != null)
            {
                Visit(context);
            }
            else
            {
                // The orchestrator of a scene is its own context, with no children: the controls are anywhere in its scene.
                foreach (var root in gameObject.scene.GetRootGameObjects()) Visit(root.transform);
            }

            void Visit(Transform current)
            {
                current.GetComponents(controls);
                foreach (var control in controls) _controlPriority[control] = index++;
                for (var i = 0; i < current.childCount; i++) Visit(current.GetChild(i));
            }
        }

        public bool IsMeasurementAddress(int addressId)
        {
            _measurementAddressIds ??= HVR_VixxyUtil.FindAllMeasurementAddresses(Context().GetComponentsInChildren<HVRMeasure>(true).ToList())
                .Select(HVRAddress.AddressToId)
                .ToHashSet();

            return _measurementAddressIds.Contains(addressId);
        }

        /// True if the value of that address is the result of an aggregator, including the aggregators which are not initialized yet.
        internal bool IsComputedAddress(int addressId)
        {
            if (_computedAddressIds == null)
            {
                _computedAddressIds = new HashSet<int>();
                foreach (var aggregator in Context().GetComponentsInChildren<HVRVixxyAggregator>(true))
                {
                    foreach (var variable in aggregator.variables)
                    {
                        if (variable.output.TryResolvePath(out var path)) _computedAddressIds.Add(HVRAddress.AddressToId(path));
                    }
                }
            }

            return _computedAddressIds.Contains(addressId);
        }

        internal void AddComputedAddress(int addressId)
        {
            IsComputedAddress(addressId); // Finds the others first
            _computedAddressIds.Add(addressId);
        }

        /// The range of an address that something uses without needing it to be networked.
        private readonly Dictionary<int, (float min, float max)> _rangesIfNetworked = new();

        /// Does not make that address networked. If something else does, whether before or after this, then the range includes this one.
        internal void RequireRangeIfNetworked(int addressId, float min, float max)
        {
            if (_rangesIfNetworked.TryGetValue(addressId, out var other))
            {
                min = Mathf.Min(min, other.min);
                max = Mathf.Max(max, other.max);
            }
            _rangesIfNetworked[addressId] = (min, max);

            foreach (var existing in _toBeNetworked)
            {
                if (existing.addressId != addressId) continue;
                existing.min = Mathf.Min(existing.min, min);
                existing.max = Mathf.Max(existing.max, max);
            }
        }

        public void RequireNetworked(int addressId, HVRVixxyNetworkingType networkingType, float defaultValue, float min, float max)
        {
            foreach (var existing in _toBeNetworked)
            {
                if (existing.addressId == addressId)
                {
                    if (networkingType == HVRVixxyNetworkingType.UpdatedExtremelyFrequently)
                    {
                        existing.networkingType = networkingType;
                    }
                    if (min < existing.min)
                    {
                        existing.min = min;
                    }
                    if (max > existing.max)
                    {
                        existing.max = max;
                    }
                    return;
                }
            }

            if (_rangesIfNetworked.TryGetValue(addressId, out var range))
            {
                min = Mathf.Min(min, range.min);
                max = Mathf.Max(max, range.max);
            }

            _toBeNetworked.Add(new HVRVixxyToBeNetworked
            {
                addressId = addressId,
                networkingType = networkingType,
                defaultValue = defaultValue,
                min = min,
                max = max,
            });
        }

        public void SignalHVRReadyBothAvatarAndNetwork(bool isWearer)
        {
            var comms = HVRCommsUtil.GetComms(this);
            foreach (var toBeNetworked in _toBeNetworked)
            {
                comms.RequireVariable(new HVRVariable
                {
                    addressId = toBeNetworked.addressId,
                    initialValue = VariableStore.GetValue(toBeNetworked.addressId),
                    variableTypeCode = HVRVariableTypeCode.Float,
                    needsInterpolation = false,
                    min = toBeNetworked.min,
                    max = toBeNetworked.max
                });
            }
        }

        private void OnDestroy()
        {
            if (_builtInAddressesNullable != null)
            {
                _builtInAddressesNullable.Destroy();
            }
            if (_hasOscAddresses) OSCAcquisitionServer.SetAvatarAddresses(gameObject.GetEntityId(), null);
            // The store of the wearer outlives the avatar. An aggregator on an object which was never active is not told that it is destroyed.
            foreach (var aggregator in _aggregators) StopListening(aggregator);
            _aggregators.Clear();
            _aggregatorsInOrder.Clear();
            HVRVixxyPersistentStore.FlushNow();
        }
    }

    public class HVRActuatorRegistrationToken
    {
        public int registeredAddressId;
        public HVRVariableStore.AddressUpdated registeredCallback;
        public IHVRVixxyActuator registeredActuator;

        public float initialValue;
    }

    internal class HVRVixxyToBeNetworked
    {
        public int addressId;
        public HVRVixxyNetworkingType networkingType;
        public float defaultValue;
        public float min;
        public float max;
    }
}
