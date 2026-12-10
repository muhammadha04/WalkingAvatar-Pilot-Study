using UnityEngine;

namespace WalkingEyeExperiment
{
    /// <summary>
    /// Character and walking clips made in iClone / Character Creator, baked by "Experiment Integration > Bake Guide
    /// Motion". Lives in Resources/&lt;folder&gt;/clips.asset next to the baked joint data (manifest.json + .bytes).
    /// </summary>
    public sealed class GuideClipSet : ScriptableObject
    {
        public GameObject character;
        public Avatar avatar;
        public AnimationClip[] clips;

        public AnimationClip Find(string clipName)
        {
            if (clips != null) foreach (var c in clips) if (c && c.name == clipName) return c;
            return null;
        }
    }
}
