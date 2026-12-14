using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Moves the four "Cannon XY" muzzle points of the player prefab onto the real tips of the X-wing's wing cannons,
// measured from the model's mesh: in each wing quadrant the outermost geometry is the cannon, and its
// front-most vertices are the muzzle.
public static class CannonFitter
{
    const string PrefabPath = "Assets/Prefabs/PlayerShip.prefab";

    [MenuItem("Lab6/Fit Laser Cannons To Model")]
    public static void Fit()
    {
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var visual = root.transform.Find("Pivot/Visual");
            if (visual == null) { Debug.LogError("[Lab6] Pivot/Visual not found in PlayerShip prefab"); return; }

            // all model vertices in Visual's local space (skip our own glow / helper parts)
            var pts = new List<Vector3>();
            foreach (var mf in visual.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.name.StartsWith("EngineGlow")) continue;
                var m = visual.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices) pts.Add(m.MultiplyPoint3x4(v));
            }
            foreach (var smr in visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                var m = visual.worldToLocalMatrix * smr.transform.localToWorldMatrix;
                foreach (var v in smr.sharedMesh.vertices) pts.Add(m.MultiplyPoint3x4(v));
            }
            if (pts.Count == 0) { Debug.LogError("[Lab6] no mesh vertices under Visual"); return; }

            float halfW = 0f, cy = 0f;
            foreach (var p in pts) { halfW = Mathf.Max(halfW, Mathf.Abs(p.x)); cy += p.y; }
            cy /= pts.Count;

            int moved = 0;
            foreach (Transform c in visual)
            {
                if (!c.name.StartsWith("Cannon ")) continue;
                float sx = c.name.Contains("R") ? 1f : -1f;
                float sy = c.name.EndsWith("U") ? 1f : -1f;
                // outermost 12 % of the span on this wing = the cannon barrel
                float maxZ = float.MinValue;
                foreach (var p in pts)
                    if (p.x * sx > halfW * 0.88f && (p.y - cy) * sy > 0f) maxZ = Mathf.Max(maxZ, p.z);
                if (maxZ == float.MinValue) { Debug.LogWarning($"[Lab6] no geometry found for {c.name}"); continue; }
                // muzzle = centre of the vertices in the last 6 cm of that barrel
                Vector3 sum = Vector3.zero; int n = 0;
                foreach (var p in pts)
                    if (p.x * sx > halfW * 0.88f && (p.y - cy) * sy > 0f && p.z > maxZ - 0.06f) { sum += p; n++; }
                Vector3 tip = sum / n;
                tip.z = maxZ + 0.04f;
                Debug.Log($"[Lab6] {c.name}: {c.localPosition} -> {tip}");
                c.localPosition = tip;
                moved++;
            }
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Debug.Log($"[Lab6] Fitted {moved} cannon muzzles to the X-wing model");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    // batch: fit the cannons, then build the Linux player
    public static void FitAndBuild()
    {
        Fit();
        bool ok = ProjectBuilder.BuildGame();
        EditorApplication.Exit(ok ? 0 : 1);
    }
}
