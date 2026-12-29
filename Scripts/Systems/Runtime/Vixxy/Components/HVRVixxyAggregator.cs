using System;
using HVR.Basis.Comms;
using HVR.Basis.Comms.HVRUtility;
using UnityEngine;

namespace HVR.Vixxy
{
    /// Computes new values from other addresses, by applying steps from top to bottom. Everyone computes the results by
    /// themselves: the inputs are networked, the results are not.
    [HelpURL("https://docs.hai-vr.dev/docs/basis/avatar-customization/calculate-new-values")]
    [AddComponentMenu("HVR.Basis/HVR Calculate New Values")]
    public class HVRVixxyAggregator : MonoBehaviour, IHVRInitializable
    {
        [SerializeField] internal HVRVixxyAggregatorVariable[] variables = { new HVRVixxyAggregatorVariable() };

        [NonSerialized] internal HVRVixxyOrchestrator orchestrator;
        [NonSerialized] internal bool IsInitialized;
        /// One for each value, once initialized.
        [NonSerialized] internal HVRVixxyAggregatorCalculation[] Calculations = Array.Empty<HVRVixxyAggregatorCalculation>();

        private void Awake()
        {
            // Without an avatar, nothing else calls this, same as controls.
            if (!IsInitialized && HVRCommsUtil.GetAvatar(this) == null) OnHVRAvatarReady(false);
        }

        public void OnHVRAvatarReady(bool isWearer)
        {
            Unregister();
            orchestrator = VixxySetup.EnsureInitialized(this, isWearer);
            IsInitialized = true;
            Register();
        }

        public void OnHVRReadyBothAvatarAndNetwork(bool isWearer)
        {
            orchestrator.SignalHVRReadyBothAvatarAndNetwork(isWearer);
        }

        private void OnDestroy()
        {
            Unregister();
        }

        /// Called by the Editor when a serialized property changes due to live edits. This is not to be invoked by anything else.
        internal void DebugOnly_ReBake()
        {
            if (!IsInitialized) return;
            Unregister();
            Register();
        }

        private void Register()
        {
            variables ??= Array.Empty<HVRVixxyAggregatorVariable>();

            var previous = Calculations;
            Calculations = new HVRVixxyAggregatorCalculation[variables.Length];
            for (var i = 0; i < variables.Length; i++)
            {
                var calculation = new HVRVixxyAggregatorCalculation(this, variables[i], orchestrator);
                Calculations[i] = calculation;
                foreach (var old in previous) if (old.OutputId == calculation.OutputId) calculation.RefusalLogged |= old.RefusalLogged;
                // All of them have to be known first: a value may use one that is below it.
                if (calculation.HasOutput) orchestrator.AddComputedAddress(calculation.OutputId);
                else HVR_VixxyUtil.LogUnusual(this, $"Value {i + 1} of \"{name}\" has no output address. It does nothing.");
            }
            foreach (var calculation in Calculations) if (calculation.HasOutput) calculation.Register();
        }

        private void Unregister()
        {
            foreach (var calculation in Calculations) calculation.Unregister();
        }
    }
}
