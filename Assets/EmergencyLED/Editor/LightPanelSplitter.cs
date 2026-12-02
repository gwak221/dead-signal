using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 맵 전체가 메시 하나로 묶인 LightPanels 를 천장 등 하나하나의 오브젝트로 나눈다.
/// - 원래 위치, 원래 머티리얼(Element) 그대로 유지
/// - 각 등의 피벗 = 그 등의 중심 (비상등의 방 범위 판정용)
/// - 결과를 LightPanels_Split.prefab 으로 저장
/// 원본 HospitalMap.fbx 와 원본 LightPanels 오브젝트는 건드리지 않는다.
///
/// 사용법: Hierarchy 에서 LightPanels 선택 → 메뉴 Tools > Dead Signal > Split Selected LightPanels
/// </summary>
public static class LightPanelSplitter
{
    const string MeshAssetPath = "Assets/EmergencyLED/LightPanels_Split_Meshes.asset";
    const string PrefabPath = "Assets/EmergencyLED/LightPanels_Split.prefab";

    [MenuItem("Tools/Dead Signal/Split Selected LightPanels")]
    static void Split()
    {
        GameObject src = Selection.activeGameObject;
        MeshFilter mf = src != null ? src.GetComponent<MeshFilter>() : null;
        MeshRenderer mr = src != null ? src.GetComponent<MeshRenderer>() : null;
        if (mf == null || mf.sharedMesh == null || mr == null)
        {
            EditorUtility.DisplayDialog("LightPanel Splitter", "Hierarchy 에서 LightPanels 오브젝트를 선택하고 실행하세요.", "확인");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<Object>(PrefabPath) != null &&
            !EditorUtility.DisplayDialog("LightPanel Splitter", "LightPanels_Split 프리팹이 이미 있습니다. 새로 만들어 덮어쓸까요?", "덮어쓰기", "취소"))
            return;

        Mesh mesh = mf.sharedMesh;
        Vector3[] v = mesh.vertices;
        Vector3[] normals = mesh.normals;
        Vector4[] tangents = mesh.tangents;
        Vector2[] uv = mesh.uv;
        Vector2[] uv2 = mesh.uv2;
        Color[] colors = mesh.colors;

        // 1) 같은 위치의 정점을 하나로 묶고(용접), 삼각형으로 이어진 정점끼리 그룹 → 그룹 하나 = 등 하나
        int[] weld = new int[v.Length];
        var keyToId = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < v.Length; i++)
        {
            Vector3Int k = Vector3Int.RoundToInt(v[i] * 10000f);
            if (!keyToId.TryGetValue(k, out int id)) { id = keyToId.Count; keyToId[k] = id; }
            weld[i] = id;
        }
        int[] parent = new int[keyToId.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }

        int subCount = mesh.subMeshCount;
        var subTris = new int[subCount][];
        for (int s = 0; s < subCount; s++)
        {
            subTris[s] = mesh.GetTriangles(s);
            int[] t = subTris[s];
            for (int i = 0; i < t.Length; i += 3) { Union(weld[t[i]], weld[t[i + 1]]); Union(weld[t[i]], weld[t[i + 2]]); }
        }

        // 2) 등마다, Element(서브메시)별 삼각형 목록 모으기
        var parts = new Dictionary<int, List<int>[]>();
        var order = new List<int>();
        for (int s = 0; s < subCount; s++)
        {
            int[] t = subTris[s];
            for (int i = 0; i < t.Length; i += 3)
            {
                int root = Find(weld[t[i]]);
                if (!parts.TryGetValue(root, out var lists))
                {
                    lists = new List<int>[subCount];
                    for (int j = 0; j < subCount; j++) lists[j] = new List<int>();
                    parts[root] = lists;
                    order.Add(root);
                }
                lists[s].Add(t[i]); lists[s].Add(t[i + 1]); lists[s].Add(t[i + 2]);
            }
        }

        // 3) 결과를 담을 루트: 원본과 같은 부모, 같은 로컬 위치/회전/스케일 → 메시 좌표가 그대로 맞는다
        var rootGo = new GameObject("LightPanels_Split");
        Undo.RegisterCreatedObjectUndo(rootGo, "Split LightPanels");
        rootGo.transform.SetParent(src.transform.parent, false);
        rootGo.transform.localPosition = src.transform.localPosition;
        rootGo.transform.localRotation = src.transform.localRotation;
        rootGo.transform.localScale = src.transform.localScale;
        rootGo.transform.SetSiblingIndex(src.transform.GetSiblingIndex() + 1);

        if (AssetDatabase.LoadAssetAtPath<Object>(MeshAssetPath) != null) AssetDatabase.DeleteAsset(MeshAssetPath);
        bool firstMesh = true;
        Material[] srcMats = mr.sharedMaterials;

        try
        {
            for (int p = 0; p < order.Count; p++)
            {
                if (p % 20 == 0) EditorUtility.DisplayProgressBar("LightPanel Splitter", $"등 분리 중 {p}/{order.Count}", (float)p / order.Count);
                List<int>[] lists = parts[order[p]];

                // 이 등이 쓰는 정점만 골라 새 번호를 매기고, 중심을 구한다
                var remap = new Dictionary<int, int>();
                var used = new List<int>();
                Bounds b = default; bool hasB = false;
                foreach (var list in lists)
                    foreach (int oi in list)
                        if (!remap.ContainsKey(oi))
                        {
                            remap[oi] = used.Count; used.Add(oi);
                            if (hasB) b.Encapsulate(v[oi]); else { b = new Bounds(v[oi], Vector3.zero); hasB = true; }
                        }
                Vector3 center = b.center;

                var nv = new Vector3[used.Count];
                for (int i = 0; i < used.Count; i++) nv[i] = v[used[i]] - center;   // 피벗을 등 중심으로

                var m = new Mesh { name = $"LightPanel_{p:000}" };
                m.vertices = nv;
                if (normals.Length == v.Length) m.normals = Pick(normals, used);
                if (tangents.Length == v.Length) m.tangents = Pick(tangents, used);
                if (uv.Length == v.Length) m.uv = Pick(uv, used);
                if (uv2.Length == v.Length) m.uv2 = Pick(uv2, used);
                if (colors.Length == v.Length) m.colors = Pick(colors, used);

                // 이 등에 실제로 쓰인 Element 만 서브메시로 남기고, 머티리얼도 같은 순서로
                var mats = new List<Material>();
                var newSubs = new List<int[]>();
                for (int s = 0; s < subCount; s++)
                {
                    if (lists[s].Count == 0) continue;
                    var t = new int[lists[s].Count];
                    for (int i = 0; i < t.Length; i++) t[i] = remap[lists[s][i]];
                    newSubs.Add(t);
                    mats.Add(s < srcMats.Length ? srcMats[s] : null);
                }
                m.subMeshCount = newSubs.Count;
                for (int s = 0; s < newSubs.Count; s++) m.SetTriangles(newSubs[s], s);
                m.RecalculateBounds();

                if (firstMesh) { AssetDatabase.CreateAsset(m, MeshAssetPath); firstMesh = false; }
                else AssetDatabase.AddObjectToAsset(m, MeshAssetPath);

                string matName = mats.Count > 0 && mats[0] != null ? mats[0].name : "none";
                var go = new GameObject($"LightPanel_{p:000}_{matName}");
                go.transform.SetParent(rootGo.transform, false);
                go.transform.localPosition = center;
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = mats.ToArray();
                r.shadowCastingMode = mr.shadowCastingMode;
                r.receiveShadows = mr.receiveShadows;
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        AssetDatabase.SaveAssets();
        PrefabUtility.SaveAsPrefabAssetAndConnect(rootGo, PrefabPath, InteractionMode.UserAction);
        Selection.activeGameObject = rootGo;
        Debug.Log($"[LightPanelSplitter] 등 {order.Count}개로 분리 → {PrefabPath}. 원본 LightPanels 는 직접 비활성화하세요.", rootGo);
    }

    static T[] Pick<T>(T[] src, List<int> idx)
    {
        var r = new T[idx.Count];
        for (int i = 0; i < idx.Count; i++) r[i] = src[idx[i]];
        return r;
    }
}
