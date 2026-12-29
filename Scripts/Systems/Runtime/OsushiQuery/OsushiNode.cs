using Unity.Scripting.LifecycleManagement;
using System;
using System.Collections.Generic;
using HVR.Basis.Comms;
using Newtonsoft.Json;

namespace HVR.Osushi
{
    [JsonObject(ItemNullValueHandling = NullValueHandling.Ignore)]
    internal class OsushiNode
    {
        public string DESCRIPTION;
        public string FULL_PATH;
        public int ACCESS;
        public string TYPE;
        public List<object> VALUE;
        /// One for each value. Only present when it is known.
        public List<OsushiRange> RANGE;
        public Dictionary<string, OsushiNode> CONTENTS;
        /// Where VALUE is read from when a program asks for it. Null if VALUE does not come from the avatar.
        [JsonIgnore] public HVRVariableStore.ListenerState Current;
    }

    internal struct OsushiRange
    {
        public float MIN;
        public float MAX;

        public OsushiRange Including(OsushiRange other) => new OsushiRange { MIN = Math.Min(MIN, other.MIN), MAX = Math.Max(MAX, other.MAX) };
    }

    /// A value of the avatar which can be set.
    internal struct OsushiInput
    {
        public OsushiRange Range;
        /// What it does, for people. Null if it is not known.
        public string Description;
        public HVRVariableStore.ListenerState Current;

        public OsushiInput Including(OsushiInput other) => new OsushiInput { Range = Range.Including(other.Range), Description = Description ?? other.Description, Current = Current };
    }

    [NoAutoStaticsCleanup]
    internal static class OsushiUtil
    {
        private static string[] paths = {
            "BrowDownLeft", "BrowDownRight", "BrowInnerUp", "BrowInnerUpLeft", "BrowInnerUpRight", "BrowLowererLeft",
            "BrowLowererRight", "BrowOuterUpLeft", "BrowOuterUpRight", "BrowPinchLeft", "BrowPinchRight",
            "CheekPuffSuck", "CheekPuffSuckLeft", "CheekPuffSuckRight", "CheekSquintLeft", "CheekSquintRight",
            "EyeLeftX", "EyeLidLeft", "EyeLidRight", "EyeRightX", "EyeSquintLeft", "EyeSquintRight", "EyeY",
            "JawClench", "JawMandibleRaise", "JawOpen", "JawX", "JawZ", "LipFunnel", "LipFunnelLowerLeft",
            "LipFunnelLowerRight", "LipFunnelUpperLeft", "LipFunnelUpperRight", "LipPucker", "LipPuckerLowerLeft",
            "LipPuckerLowerRight", "LipPuckerUpperLeft", "LipPuckerUpperRight", "LipSuckCornerLeft",
            "LipSuckCornerRight", "LipSuckLower", "LipSuckLowerLeft", "LipSuckLowerRight", "LipSuckUpper",
            "LipSuckUpperLeft", "LipSuckUpperRight", "MouthClosed", "MouthCornerPullLeft", "MouthCornerPullRight",
            "MouthCornerSlantLeft", "MouthCornerSlantRight", "MouthDimpleLeft", "MouthDimpleRight", "MouthFrownLeft",
            "MouthFrownRight", "MouthLowerDownLeft", "MouthLowerDownRight", "MouthLowerX", "MouthPressLeft",
            "MouthPressRight", "MouthRaiserLower", "MouthRaiserUpper", "MouthSmileLeft", "MouthSmileRight",
            "MouthStretchLeft", "MouthStretchRight", "MouthTightenerLeft", "MouthTightenerRight",
            "MouthUpperDeepenLeft", "MouthUpperDeepenRight", "MouthUpperUpLeft", "MouthUpperUpRight", "MouthUpperX",
            "NasalConstrictLeft", "NasalConstrictRight", "NasalDilationLeft", "NasalDilationRight", "NeckFlexLeft",
            "NeckFlexRight", "NoseSneerLeft", "NoseSneerRight", "SoftPalateClose", "ThroatSwallow", "TongueArchY",
            "TongueOut", "TongueRoll", "TongueShape", "TongueTwistLeft", "TongueTwistRight", "TongueX", "TongueY",
        };

        internal static IReadOnlyList<string> FaceTrackingParameterNames => paths;

        internal static OsushiNode CreateFaceTrackingNodes(bool nativeFaceTracking)
        {
            return new OsushiNode
            {
                DESCRIPTION = "root node",
                FULL_PATH = "/",
                ACCESS = 0,
                CONTENTS = new Dictionary<string, OsushiNode>
                {
                    ["avatar"] = new()
                    {
                        FULL_PATH = "/avatar",
                        ACCESS = 0,
                        CONTENTS = new Dictionary<string, OsushiNode>
                        {
                            ["change"] = new()
                            {
                                DESCRIPTION = "",
                                FULL_PATH = "/avatar/change",
                                ACCESS = 3,
                                TYPE = "s",
                                VALUE = new List<object>
                                {
                                    "avtr_00000000-89b1-4313-aa2d-000000000000"
                                }
                            },
                            ["name"] = new()
                            {
                                FULL_PATH = "/avatar/name",
                                ACCESS = 1,
                                TYPE = "s",
                                VALUE = new List<object> { "Basis" }
                            },
                            ["avatarfullfacetracking"] = new()
                            {
                                FULL_PATH = "/avatar/avatarfullfacetracking",
                                ACCESS = 1,
                                TYPE = nativeFaceTracking ? "T" : "F",
                                VALUE = new List<object> { nativeFaceTracking }
                            },
                            ["parameters"] = new()
                            {
                                FULL_PATH = "/avatar/parameters",
                                ACCESS = 0,
                                CONTENTS = new Dictionary<string, OsushiNode>
                                {
                                    ["FT"] = new()
                                    {
                                        FULL_PATH = "/avatar/parameters/FT",
                                        ACCESS = 0,
                                        CONTENTS = new Dictionary<string, OsushiNode>
                                        {
                                            ["v2"] = new()
                                            {
                                                FULL_PATH = "/avatar/parameters/FT/v2",
                                                ACCESS = 0,
                                                CONTENTS = MakeParams()
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    },
                    ["chatbox"] = new()
                    {
                        DESCRIPTION = "Basis ChatBox OSC endpoints.",
                        FULL_PATH = "/chatbox",
                        ACCESS = 0,
                        CONTENTS = new Dictionary<string, OsushiNode>
                        {
                            ["input"] = new()
                            {
                                DESCRIPTION = "Accepted signatures: (string [, sendImmediately [, playNotificationSound]]) and (bool typing).",
                                FULL_PATH = "/chatbox/input",
                                ACCESS = 2,
                            }
                        }
                    }
                }
            };
        }

        private static Dictionary<string, OsushiNode> MakeParams()
        {
            var dict = new Dictionary<string, OsushiNode>();
            foreach (var path in paths)
            {
                P(path, dict);
            }

            return dict;
        }

        private static void P(string path, Dictionary<string, OsushiNode> results)
        {
            results[path] = new OsushiNode
            {
                FULL_PATH = $"/avatar/parameters/FT/v2/{path}",
                ACCESS = 3,
                TYPE = "f",
                VALUE = new List<object> { 0.0 }
            };
        }
    }
}
