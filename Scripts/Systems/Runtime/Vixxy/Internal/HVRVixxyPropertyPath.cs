using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Basis.Scripts.BasisSdk.Constraints;
using Basis.Scripts.LayeredControl;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace HVR.Vixxy
{
    /// Where a value is inside a component, written like Unity's serialized property paths and animated properties:
    /// "sources.Array.data[1].weight" is the field weight, of the item 1, of the list sources.<br/>
    /// This follows any path. HVR_VixxyPermitted has the list of the ones which controls may use.
    internal sealed class HVRVixxyPropertyPath
    {
        private const string ArrayStep = "Array";
        private const string ItemStart = "data[";

        /// What Unity saves under another name than the one of the C# member. Names which are not here are used as they are.
        [NoAutoStaticsCleanup] private static readonly List<(Type type, string saved, string member)> OtherNames = new()
        {
            // This property gives the renderer its own instance of the materials
            (typeof(Renderer), "m_Materials", nameof(Renderer.materials)),
            // Basis replaces the constraints of Unity when an avatar loads: these are the names on the constraints of Unity
            (typeof(BasisConstraintBase), "m_Weight", nameof(BasisConstraintBase.weight)),
            (typeof(BasisConstraintBase), "m_Sources", "sources"),
        };

        /// The same path for BasisLayeredControl.
        internal ControlledAccessor[] Steps { get; private set; }
        /// The type of the value at the end of the path.
        internal Type ValueType { get; private set; }
        /// The path with the names of the C# members, and without the positions in the lists: "sources[].weight"
        internal string Pattern { get; private set; }
        /// For each step, its field or property, or null for an item of a list.
        private MemberInfo[] _members;

        /// The path of an item of a list.
        internal static string ItemOf(string listPath, int index) => $"{listPath}.{ArrayStep}.{ItemStart}{index.ToString(CultureInfo.InvariantCulture)}]";

        /// False if this is a single name.
        internal static bool HasSeveralSteps(string path) => path != null && path.IndexOfAny(new[] { '.', '[' }) >= 0;

        /// Finds the members of that path, starting from a type of component.
        internal static HVRVixxyPropertyBakeResult Resolve(Type componentType, string text, out HVRVixxyPropertyPath path)
        {
            path = null;
            if (!TryParse(text, out var parsed)) return HVRVixxyPropertyBakeResult.PathIsNotParseable;

            var steps = new ControlledAccessor[parsed.Count];
            var members = new MemberInfo[parsed.Count];
            var pattern = new StringBuilder();
            var type = componentType;
            for (var i = 0; i < parsed.Count; i++)
            {
                var (name, index) = parsed[i];
                if (name == null)
                {
                    type = ItemTypeOf(type);
                    if (type == null) return HVRVixxyPropertyBakeResult.PathDoesNotExist;
                    steps[i] = new ControlledAccessor { type = ControlledAccessorType.Index, index = index };
                    pattern.Append("[]");
                    continue;
                }

                name = MemberNameOf(type, name);
                var member = FindMember(type, name);
                if (member == null) return HVRVixxyPropertyBakeResult.PathDoesNotExist;

                var isField = member is FieldInfo;
                type = isField ? ((FieldInfo)member).FieldType : ((PropertyInfo)member).PropertyType;
                var isWritable = isField ? !((FieldInfo)member).IsInitOnly : ((PropertyInfo)member).CanWrite;
                // Changing something inside a struct means writing all of the struct
                if (!isWritable && (i == parsed.Count - 1 || type.IsValueType)) return HVRVixxyPropertyBakeResult.PathCannotBeWritten;

                steps[i] = new ControlledAccessor { type = isField ? ControlledAccessorType.Field : ControlledAccessorType.Property, name = name };
                members[i] = member;
                if (i > 0) pattern.Append('.');
                pattern.Append(name);
            }

            path = new HVRVixxyPropertyPath { Steps = steps, ValueType = type, Pattern = pattern.ToString(), _members = members };
            return HVRVixxyPropertyBakeResult.Success;
        }

        /// The current value. False if this component does not have it, for example because a list has fewer items.
        internal bool TryRead(Component component, out object value)
        {
            value = component;
            for (var i = 0; i < Steps.Length; i++)
            {
                if (value == null) return false;
                if (_members[i] is FieldInfo field) value = field.GetValue(value);
                else if (_members[i] is PropertyInfo property)
                {
                    // Only reading must not create instances of the materials
                    if (value is Renderer renderer && property.Name == nameof(Renderer.materials)) value = renderer.sharedMaterials;
                    else value = property.GetValue(value);
                }
                else
                {
                    if (value is not IList list || Steps[i].index >= list.Count) return false;
                    value = list[Steps[i].index];
                }
            }
            return true;
        }

        /// Each step is either a name, or an index when the name is null.
        private static bool TryParse(string text, out List<(string name, int index)> steps)
        {
            steps = new List<(string, int)>();
            if (string.IsNullOrEmpty(text)) return false;

            var parts = text.Split('.');
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part == ArrayStep && i > 0 && i + 1 < parts.Length && parts[i + 1].StartsWith(ItemStart, StringComparison.Ordinal))
                {
                    i++;
                    if (!parts[i].EndsWith("]", StringComparison.Ordinal)) return false;
                    var number = parts[i].Substring(ItemStart.Length, parts[i].Length - ItemStart.Length - 1);
                    if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return false;
                    steps.Add((null, index));
                }
                else
                {
                    if (part == "" || part.IndexOfAny(new[] { '[', ']' }) >= 0) return false;
                    steps.Add((part, 0));
                }
            }
            return true;
        }

        private static string MemberNameOf(Type type, string name)
        {
            foreach (var other in OtherNames)
            {
                if (other.saved == name && other.type.IsAssignableFrom(type)) return other.member;
            }
            return name;
        }

        private static MemberInfo FindMember(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            // The private members of a base class are only found by asking that class. Fields first, as this is what Unity saves.
            for (var declaring = type; declaring != null; declaring = declaring.BaseType)
            {
                var field = declaring.GetField(name, flags);
                if (field != null) return field;
            }
            for (var declaring = type; declaring != null; declaring = declaring.BaseType)
            {
                foreach (var property in declaring.GetProperties(flags))
                {
                    if (property.Name == name && property.CanRead && property.GetIndexParameters().Length == 0) return property;
                }
            }
            return null;
        }

        /// Null if this is not a list. These are the two kinds of lists that Unity saves.
        private static Type ItemTypeOf(Type type)
        {
            if (type.IsArray) return type.GetArrayRank() == 1 ? type.GetElementType() : null;
            return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) ? type.GetGenericArguments()[0] : null;
        }
    }
}
