using System;

namespace HVR.Basis.Comms.OSC
{
    /// What is known about an OSC path, found once instead of comparing and hashing the string for every message.
    /// Made by the thread that receives the messages; the routing part belongs to the main thread.
    internal sealed class OscPathInfo
    {
        internal const string AvatarParametersPrefix = "/avatar/parameters/";
        internal const string FaceTrackingPrefix = "/avatar/parameters/FT/v2/";
        internal const string EyeLidLeftPath = FaceTrackingPrefix + "EyeLidLeft";
        internal const string EyeLidRightPath = FaceTrackingPrefix + "EyeLidRight";
        internal const string EyeLidPath = FaceTrackingPrefix + "EyeLid";

        internal readonly string Path;
        internal readonly string NormalizedPath;
        internal readonly bool IsFaceTracking;
        internal readonly bool IsLeftEyeLid;
        internal readonly bool IsRightEyeLid;
        internal bool IsEyeLid => IsLeftEyeLid || IsRightEyeLid;

        /// Main thread only. 0 until it is needed.
        internal int AddressId;
        /// Main thread only. Where BasisOscService sends the messages of this path; remade when the subscriptions change.
        internal BasisOscService.PathRoute Route;

        internal OscPathInfo(string path)
        {
            Path = path;
            NormalizedPath = Normalize(path);
            IsFaceTracking = path.StartsWith(FaceTrackingPrefix, StringComparison.Ordinal);
            IsLeftEyeLid = path == EyeLidLeftPath || path == EyeLidPath;
            IsRightEyeLid = path == EyeLidRightPath || path == EyeLidPath;
        }

        internal static string Normalize(string path) => path.StartsWith(AvatarParametersPrefix, StringComparison.Ordinal)
            ? path.Substring(AvatarParametersPrefix.Length)
            : path;
    }
}
