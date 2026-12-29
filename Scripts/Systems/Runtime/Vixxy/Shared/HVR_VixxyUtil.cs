using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using HVR.Basis.Comms;
using UnityEngine;
// ReSharper disable SuggestVarOrType_BuiltInTypes

namespace HVR.Vixxy
{
    public static class HVR_VixxyUtil
    {
        public const float BogusInitializationNumber = float.MinValue + 1.23456789f;

        [HideInCallstack]
        public static void Log(object caller, string str)
        {
#if HVR_VIXXY_IS_IN_BASIS
            BasisDebug.Log($"({Header(caller)}) {str}");
#else
            HVR_Logging.Log(caller, str);
#endif
        }

        [HideInCallstack]
        public static void LogError(object caller, string str)
        {
#if HVR_VIXXY_IS_IN_BASIS
            BasisDebug.LogError($"({Header(caller)}) {str}");
#else
            HVR_Logging.LogError(caller, str);
#endif
        }

        [HideInCallstack]
        public static void LogUnusual(object caller, string str)
        {
#if HVR_VIXXY_IS_IN_BASIS
            BasisDebug.LogWarning($"({Header(caller)}) {str}");
#else
            HVR_Logging.LogUnusual(caller, str);
#endif
        }

        private static string Header(object caller)
        {
            var callerType = caller is Type t ? t.Name : caller.GetType().Name;
            return callerType;
        }

        /// Given a list of components that is known to have destroyed components in it, clean it.
        public static void RemoveDestroyedFromList(List<Component> listToClean)
        {
            for (var i = listToClean.Count - 1; i >= 0; i--)
                if (null == listToClean[i])
                    listToClean.RemoveAt(i);
        }

        /// Given a list of GameObjects that is known to have destroyed GameObjects in it, clean it.
        public static void RemoveDestroyedFromList(List<GameObject> listToClean)
        {
            for (var i = listToClean.Count - 1; i >= 0; i--)
                if (null == listToClean[i])
                    listToClean.RemoveAt(i);
        }

        /// Sanitize managed references. Even though this could clean any list, only use this on fields that use SerializeReference for semantic purposes and to track issues.
        public static void SanitizeFieldOfTypeSerializeReference<T>(List<T> listToClean)
        {
            // SerializeReference can sometimes contain null if the component was created in a newer version, and then run in a lower version
            // (failed to deserialize property type? e.g. Vixxy JiggleRigProperty).
            for (var i = listToClean.Count - 1; i >= 0; i--)
                if (null == listToClean[i])
                    listToClean.RemoveAt(i);
        }

        /// Enables or disables a component, when applicable. If the component is a transform, then by convention, its GameObject is set active or inactive.
        /// If the component does not have a .enabled state, it is a no-op.
        public static void SetToggleState(Component component, bool isOn)
        {
            switch (component)
            {
                case Transform: component.gameObject.SetActive(isOn); break;
                case Behaviour thatBehaviour: thatBehaviour.enabled = isOn; break;

                // Counter-intuitively, .enabled does not imply Behaviour.
                // The following should cover all known components.
                // (CharacterController is a Collider, and SpriteMask is a Renderer).
                case Renderer thatRenderer: thatRenderer.enabled = isOn; break;
                case Collider thatCollider: thatCollider.enabled = isOn; break;
                case Cloth thatCloth: thatCloth.enabled = isOn; break;
                case LODGroup thatLod: thatLod.enabled = isOn; break;
                // else, there is no effect on other components as they may not have a .enabled property.
            }
        }

        /// Get the enabled state of a component. If the component is a transform, then by convention, we get the activeSelf of its GameObject.
        /// If the component does not have a .enabled state, this returns true.
        public static bool GetToggleState(Component component)
        {
            return component switch
            {
                Transform => component.gameObject.activeSelf,
                Behaviour thatBehaviour => thatBehaviour.enabled,

                // Counter-intuitively, .enabled does not imply Behaviour.
                // The following should cover all known components.
                // (CharacterController is a Collider, and SpriteMask is a Renderer).
                Renderer thatRenderer => thatRenderer.enabled,
                Collider thatCollider => thatCollider.enabled,
                Cloth thatCloth => thatCloth.enabled,
                LODGroup thatLod => thatLod.enabled,
                _ => true
            };
        }

        public static string ResolveAbsolutePath(Transform element)
        {
            return ResolveRelativePathInternal(null, element);
        }

        /// Gets the path of child relative to root, like an animation path that ignores the presence of Animator components.
        public static string ResolveRelativePath(Transform root, Transform child)
        {
            if (root == null) throw new ArgumentNullException(nameof(root)); // Explicitly disallow null for this public method.

            return ResolveRelativePathInternal(root, child);
        }

        private static string ResolveRelativePathInternal(Transform rootNullable, Transform child)
        {
            if (rootNullable == child) return "";

            if (child.parent != rootNullable && child.parent != null) return $"{ResolveRelativePathInternal(rootNullable, child.parent)}/{child.name}";

            return child.name;
        }


        /// Generates a path-like string, which is like a relative path, but adds a "//N" suffix whenever a member of the path has a
        /// sibling of the same name. The first gets no suffix, the second gets "//1", the third gets "//2", etc.<br/>
        /// This path-like string is not meant to be used to resolve the transform back, it is used to generate addresses.
        public static string GenerateRelativeLikePath(Transform root, Transform child)
        {
            if (root == null) throw new ArgumentNullException(nameof(root)); // Explicitly disallow null for this public method.

            return GenerateMashPathInternal(root, child);
        }

        private static string GenerateMashPathInternal(Transform rootNullable, Transform child)
        {
            if (rootNullable == child) return "";

            var currentChildName = child.name;
            var increment = 0;
            if (child.parent != null)
            {
                foreach (Transform o in child.parent)
                {
                    if (o == child)
                    {
                        break;
                    }
                    if (o.name == currentChildName)
                    {
                        increment++;
                    }
                }
            }

            var thisLevel = increment == 0 ? currentChildName : $"{currentChildName}//{increment}";

            if (child.parent != rootNullable && child.parent != null) return $"{GenerateMashPathInternal(rootNullable, child.parent)}/{thisLevel}";

            return thisLevel;
        }

        // Calculates a SHA1 hash of a string, to mimic hashes of commits. The default length is 7, to mimic the default length of
        // short hashes on git. Do not use this for cryptographic purposes, this is meant for use in the creation of unique names for
        // parameters.
        public static string SimpleSha1(string str, int length = 7)
        {
            using var sha = SHA1.Create();
            return BitConverter.ToString(sha.ComputeHash(new UTF8Encoding().GetBytes(str)))
                .Replace("-", "")
                .ToLowerInvariant()
                .Substring(0, length);
        }

        // Calculates a SHA1 hash of a string, which is 20 bytes.
        public static byte[] FullSha1(string str)
        {
            using var sha = SHA1.Create();
            return sha.ComputeHash(new UTF8Encoding().GetBytes(str));
        }

        public static string FromSha1ToString(byte[] fullShaBytes)
        {
            return BitConverter.ToString(fullShaBytes)
                .Replace("-", "")
                .ToLowerInvariant();
        }

        public static List<string> FindAllMeasurementAddresses(List<HVRMeasure> allMeasureComponents)
        {
            var result = new List<string>();
            foreach (var measure in allMeasureComponents)
            {
                switch (measure.measurementType)
                {
                    case HVRMeasureType.Distance:
                    case HVRMeasureType.Angle:
                    case HVRMeasureType.RotationDifference:
                    case HVRMeasureType.Speed:
                        AddAddressIfNotEmpty(result, measure.valueAddress);
                        AddAddressIfNotEmpty(result, measure.changeOverTimeAddress);
                        break;
                    case HVRMeasureType.Raycast:
                        AddAddressIfNotEmpty(result, measure.valueAddress);
                        AddAddressIfNotEmpty(result, measure.changeOverTimeAddress);
                        AddAddressIfNotEmpty(result, measure.hitAddress);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }
            return result;
        }

        private static void AddAddressIfNotEmpty(List<string> addresses, HVRAddressSelectorToggle addressSelector)
        {
            if (addressSelector.isActive && addressSelector.address.TryResolvePath(out var address))
            {
                addresses.Add(address);
            }
        }
    }
}
