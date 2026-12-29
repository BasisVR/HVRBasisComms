using System;
using HVR.Basis.Comms;
using UnityEngine;

namespace HVR.Vixxy
{
    /// Calculates one value of an aggregator while the avatar is used. This is apart from the value, because Unity may replace the
    /// values with copies when they are changed in the inspector.
    internal class HVRVixxyAggregatorCalculation
    {
        internal readonly HVRVixxyOrchestrator orchestrator;
        /// How to name it in the log.
        internal readonly string name;
        internal readonly int OutputId;
        internal readonly int[] InputIds;
        internal readonly float[] InputValues;
        internal readonly float[] LineResults;
        /// Something changed since the result was last computed.
        internal bool NeedsUpdate;
        /// True when it cannot be computed: it is in a loop, it depends on one, or another one has the same output.
        internal bool IsRefused;
        internal bool RefusalLogged;
        /// False when nothing needs the result: it is not computed then.
        internal bool IsUsed;
        internal float Result;

        private readonly HVRVixxyAggregatorBake _bake;
        private readonly bool[] _isInputLimited;
        private readonly HVRVixxyAggregatorInputRange[] _ranges;
        private bool _hasResult;
        private bool _mustSendResult;
        private bool _isRegistered;

        internal bool HasOutput => OutputId != 0;

        internal HVRVixxyAggregatorCalculation(HVRVixxyAggregator component, HVRVixxyAggregatorVariable variable, HVRVixxyOrchestrator orchestrator)
        {
            this.orchestrator = orchestrator;
            var steps = variable.steps ?? Array.Empty<HVRVixxyAggregatorStep>();
            var inputRanges = variable.inputRanges ?? Array.Empty<HVRVixxyAggregatorInputRange>();
            if (variable.output.TryResolvePath(out var outputPath)) OutputId = HVRAddress.AddressToId(outputPath);
            name = $"\"{outputPath}\" of \"{component.name}\"";

            _bake = HVRVixxyAggregatorBake.Of(steps);
            LineResults = new float[steps.Length];
            var count = _bake.inputs.Length;
            InputIds = new int[count];
            InputValues = new float[count];
            _isInputLimited = new bool[count];
            _ranges = new HVRVixxyAggregatorInputRange[count];
            for (var i = 0; i < count; i++)
            {
                InputIds[i] = HVRAddress.AddressToId(_bake.inputs[i]);
                _ranges[i] = HVRVixxyAggregatorInputRange.Find(inputRanges, _bake.inputs[i]);
            }
        }

        /// The orchestrator already has to know which addresses are computed, as these are not networked.
        internal void Register()
        {
            for (var i = 0; i < InputIds.Length; i++)
            {
                var id = InputIds[i];
                _isInputLimited[i] = !HVRAddress.IsSystemAddressId(id) && !orchestrator.IsMeasurementAddress(id) && !orchestrator.IsComputedAddress(id);
                if (!_isInputLimited[i]) continue;
                if (_ranges[i].notSynced)
                {
                    orchestrator.RequireRangeIfNetworked(id, _ranges[i].min, _ranges[i].max);
                }
                else
                {
                    // When a control already needs that address, this only makes its range larger if necessary.
                    orchestrator.RequireNetworked(id, HVRVixxyNetworkingType.Automatic, 0f, _ranges[i].min, _ranges[i].max);
                }
            }

            _isRegistered = true;
            orchestrator.RegisterAggregator(this);
            for (var i = 0; i < InputIds.Length; i++) InputValues[i] = LimitInput(i, orchestrator.VariableStore.GetValue(InputIds[i]));
            NeedsUpdate = true;
        }

        internal void Unregister()
        {
            if (!_isRegistered) return;
            _isRegistered = false;
            orchestrator.UnregisterAggregator(this);
        }

        /// False if the avatar itself gives the value of that input.
        internal bool IsExternalInput(int index, out float min, out float max)
        {
            min = _ranges[index].min;
            max = _ranges[index].max;
            return _isInputLimited[index];
        }

        /// The others receive the networked inputs limited to their range. The wearer has to limit them too, to get the same result.
        /// This includes the ones which are not synced by this, as something else may do it.
        private float LimitInput(int index, float value)
        {
            return _isInputLimited[index] ? Mathf.Clamp(value, _ranges[index].min, _ranges[index].max) : value;
        }

        internal void OnAddressUpdated(int addressId, float value)
        {
            for (var i = 0; i < InputIds.Length; i++)
            {
                if (InputIds[i] != addressId) continue;

                // Called every time a value is submitted, even if it is the same as before.
                var limited = LimitInput(i, value);
                if (limited == InputValues[i]) return;
                InputValues[i] = limited;
                NeedsUpdate = true;
                if (IsUsed) orchestrator.PassAggregatorChanged();
                return;
            }

            // Something else wrote to the output, such as a menu item: put the result back.
            if (addressId == OutputId && _hasResult && !IsRefused && !Mathf.Approximately(value, Result)) SendResultAgain();
        }

        /// The result is passed on at the next update even if it is still the same.
        internal void SendResultAgain()
        {
            _mustSendResult = true;
            NeedsUpdate = true;
            if (IsUsed) orchestrator.PassAggregatorChanged();
        }

        /// For the inspector: the result of every step with the current inputs, even of those which are skipped. LineResults does not have these.
        internal float[] EveryLine()
        {
            var lines = new float[LineResults.Length];
            _bake.Evaluate(InputValues, lines, true);
            return lines;
        }

        /// Computes the result. Returns true if it has to be passed on.
        internal bool TryUpdate()
        {
            NeedsUpdate = false;
            var newResult = _bake.Evaluate(InputValues, LineResults);
            if (float.IsNaN(newResult) || float.IsInfinity(newResult)) return false; // Very large inputs, from OSC for example.

            if (_hasResult && !_mustSendResult && Mathf.Approximately(newResult, Result)) return false;

            _hasResult = true;
            _mustSendResult = false;
            Result = newResult;
            return true;
        }
    }
}
