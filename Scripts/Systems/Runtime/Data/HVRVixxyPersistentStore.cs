using Unity.Scripting.LifecycleManagement;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace HVR.Basis.Comms
{
    [AutoStaticsCleanup]
    public static partial class HVRVixxyPersistentStore
    {
        private const string FileName = "VixxyAvatarCustomization.BAS";
        private const float FlushDebounceSeconds = 1f;
        private const float RetrySeconds = 30f;

        private static Dictionary<string, float> _values;
        private static bool _dirty;
        private static float _flushAtRealtime;

        private static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        private static void EnsureLoaded()
        {
            if (_values != null) return;
            _values = new Dictionary<string, float>();
            try
            {
                var path = FilePath;
                if (!File.Exists(path)) return;

                var root = JsonUtility.FromJson<Root>(File.ReadAllText(path));
                if (root?.entries == null) return;

                foreach (var entry in root.entries)
                {
                    if (!string.IsNullOrEmpty(entry.key) &&
                        float.TryParse(entry.value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    {
                        _values[entry.key] = value;
                    }
                }
            }
            catch (Exception e)
            {
                BasisDebug.LogWarning("Vixxy customization load failed: " + e.Message);
            }
        }

        public static bool TryGet(string key, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(key)) return false;
            EnsureLoaded();
            return _values.TryGetValue(key, out value);
        }

        public static void Set(string key, float value, float defaultValue)
        {
            if (string.IsNullOrEmpty(key)) return;
            EnsureLoaded();

            if (Mathf.Approximately(value, defaultValue))
            {
                if (!_values.Remove(key)) return;
            }
            else
            {
                Write(key, value);
                return;
            }

            MarkDirty();
        }

        /// Keys of a value remembered in "this avatar". Uploads sharing a content group are the same avatar.<br/>
        /// Without a content group, the only key is the one of this specific upload.
        internal static bool TryResolveAvatarKeys(string avatarUniqueId, string contentGroupId, string address, out string key, out string legacyKey)
        {
            var uploadKey = string.IsNullOrEmpty(avatarUniqueId) ? null : $"avatar:{avatarUniqueId}|{address}";
            if (string.IsNullOrWhiteSpace(contentGroupId))
            {
                key = uploadKey;
                legacyKey = null;
            }
            else
            {
                key = $"group:{contentGroupId.Trim().ToLowerInvariant()}|{address}";
                legacyKey = uploadKey;
            }
            return key != null;
        }

        /// A value which was only saved under legacyKey is copied to key, so that the other uploads of the group find it.
        internal static bool TryRestore(string key, string legacyKey, out float value)
        {
            if (TryGet(key, out value)) return true;
            if (!TryGet(legacyKey, out value)) return false;

            Write(key, value);
            return true;
        }

        internal static void Save(string key, string legacyKey, float value, float defaultValue)
        {
            if (legacyKey == null)
            {
                Set(key, value, defaultValue);
                return;
            }

            // The group keeps default values: without an entry, the old save of another upload would be restored.
            Write(key, value);
            // Kept up to date for clients which don't know about content groups.
            Set(legacyKey, value, defaultValue);
        }

        private static void Write(string key, float value)
        {
            EnsureLoaded();
            if (_values.TryGetValue(key, out var existing) && Mathf.Approximately(existing, value)) return;
            _values[key] = value;
            MarkDirty();
        }

        private static void MarkDirty()
        {
            _dirty = true;
            _flushAtRealtime = Time.realtimeSinceStartup + FlushDebounceSeconds;
        }

        public static void Tick()
        {
            if (!_dirty) return;
            if (Time.realtimeSinceStartup < _flushAtRealtime) return;
            FlushNow();
        }

        public static void FlushNow()
        {
            if (!_dirty || _values == null) return;
            _dirty = false;
            try
            {
                var root = new Root { entries = new List<Entry>(_values.Count) };
                foreach (var pair in _values)
                {
                    root.entries.Add(new Entry { key = pair.Key, value = pair.Value.ToString(CultureInfo.InvariantCulture) });
                }
                var path = FilePath;
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(root));
                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            catch (Exception e)
            {
                _dirty = true;
                _flushAtRealtime = Time.realtimeSinceStartup + RetrySeconds;
                BasisDebug.LogWarning("Vixxy customization save failed: " + e.Message);
            }
        }

        [Serializable]
        private class Entry
        {
            public string key;
            public string value;
        }

        [Serializable]
        private class Root
        {
            public List<Entry> entries;
        }
    }
}
