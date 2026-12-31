using Basis.Scripts.LayeredControl;
using HVR.Vixxy;
using UnityEngine;

namespace HVR.Basis.Comms
{
    /// One blendshape of one renderer that face tracking moves. However many addresses move it, the last value wins.
    ///
    /// Face tracking writes it directly, unless something else (such as a Vixxy control) has a layer on the same blendshape in
    /// BasisLayeredControl. This is rare, and layers cost several times more. Once shared, it stays in BasisLayeredControl, with two layers:
    /// one for the tracked value, and one below everything else which holds the blendshape at 0 from the moment that tracking stopped once,
    /// so that the face is left neutral and the controls show again.
    internal sealed class TrackedBlendshape
    {
        public readonly SkinnedMeshRenderer Renderer;
        public readonly string Name;
        private readonly int _index;

        private float _weight;
        private bool _hasWeight; // False until the first value since tracking started.
        private bool _isLeftNeutral; // Tracking stopped at least once.

        // Null unless it is shared.
        private BasisLayeredControl _layered;
        private ControlledProperty _property;
        private ControlLayer _tracked;
        private ControlLayer _neutral;

        public TrackedBlendshape(SkinnedMeshRenderer renderer, string name, int index)
        {
            Renderer = renderer;
            Name = name;
            _index = index;
        }

        /// Called when something else has a layer on this blendshape.
        public void Share(BasisLayeredControl layered, ControlledProperty property, bool isShown, Object owner)
        {
            if (_property != null) return;

            _layered = layered;
            _property = property;
            var path = new[] { new ControlledAccessor { type = ControlledAccessorType.BlendShape, name = Name } };
            _tracked = layered.Register(Renderer, path, HVRVixxyOrchestrator.FaceTrackingPriority, null, owner);
            _neutral = layered.Register(Renderer, path, int.MaxValue, null, owner);
            _neutral.SetValue(LayeredValue.Of(0f), _isLeftNeutral ? 1f : 0f);
            if (!_hasWeight || !isShown) return;

            // BasisLayeredControl does not know about the weights that were written directly.
            _property.Invalidate();
            _tracked.SetValue(LayeredValue.Of(_weight), 1f);
        }

        /// Returns true if there are layers to apply.
        public bool SetWeight(float weight, bool isShown)
        {
            // Blinking, visemes and idle expressions write blendshapes directly: a value that stays the same does not take the blendshape from them.
            if (_hasWeight && _weight == weight) return false;
            if (Renderer == null) return false;

            // They may have moved it since the last value that was applied.
            if (!_hasWeight && _property != null) _property.Invalidate();
            _hasWeight = true;
            _weight = weight;
            return isShown && Apply();
        }

        /// Shows the latest value again, after Hide. Returns true if there are layers to apply.
        public bool Show() => _hasWeight && Renderer != null && Apply();

        /// Returns true if there are layers to apply.
        public bool Hide()
        {
            _isLeftNeutral = true;
            if (Renderer == null) return false;
            if (_property == null)
            {
                var mesh = Renderer.sharedMesh;
                if (mesh != null && _index < mesh.blendShapeCount) Renderer.SetBlendShapeWeight(_index, 0f);
                return false;
            }

            // Written even if nothing changed for the layers, as others may have moved the blendshape.
            _property.Invalidate();
            _layered.MarkDirty(_property);
            _tracked.SetOpacity(0f);
            _neutral.SetOpacity(1f);
            return true;
        }

        /// The next value counts as the first one.
        public void Forget() => _hasWeight = false;

        /// The neutral layer stays if it is used, otherwise the blendshape would go back to the weight it had when the property was made.
        public void Release()
        {
            if (_property == null) return;
            _tracked.Release();
            if (!_isLeftNeutral) _neutral.Release();
            _layered = null;
            _property = null;
            _tracked = null;
            _neutral = null;
        }

        private bool Apply()
        {
            if (_property == null)
            {
                Renderer.SetBlendShapeWeight(_index, _weight);
                return false;
            }
            _tracked.SetValue(LayeredValue.Of(_weight), 1f);
            return true;
        }
    }
}
