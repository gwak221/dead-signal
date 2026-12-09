using System.Collections.Generic;
using DeadSignal.Audio;
using UnityEngine;

/// <summary>
/// 암전 복구용 전기 패널. elec_panel 프리팹 인스턴스 루트(OpenableFurniture 가 있는 오브젝트)에 직접 붙인다.
///  - 추격 암전(ChaseBlackoutZone)만 복구한다. 비콘 방 암전(EmergencyLight)은 영구 — 복구 대상이 아니다.
///  - 패널 위치가 ChaseBlackoutZone 의 암전 상자 안에 있으면
///    그 구역 오브젝트(empty)가 Zone Objects 에 자동으로 들어간다 (에디터에서 바로, Play 시작 때 한 번 더).
///  - 자동으로 넣기만 하고 빼지는 않는다. 패널을 구역 밖으로 옮겼으면 목록에서 직접 지운다.
///  - 장식용(DecorativeOpenable) 표시를 떼어 E 로 문을 열 수 있게 만든다.
///  - 패널 안쪽에 F 판정용 스위치(Trigger)를 만든다. 문이 열려 있고 연결된 구역이 암전 중일 때만
///    "[F] RESTORE POWER" 가 뜨고, F 를 누르면 지금 꺼져 있는 구역만 깜빡이다 확 켜진다.
///    (비콘 방 암전과 겹친 조명은 BlackoutLock 규칙에 따라 꺼진 채로 남는다)
///  - 모든 비콘이 켜진 뒤(GameProgress.EscapeUnlocked)에는 어떤 암전도 복구하지 못한다.
/// </summary>
[DisallowMultipleComponent]
public class BlackoutBreaker : MonoBehaviour
{
    [Tooltip("직접 연결할 추격 암전 오브젝트(ChaseBlackoutZone). 자식에 있는 것도 포함. " +
             "패널이 암전 범위 안에 있으면 그 구역이 자동으로 들어간다.")]
    public GameObject[] zoneObjects;
    public string prompt = "[F] RESTORE POWER";
    [Tooltip("F 를 눌렀을 때 소리 (AudioManager 이름, 비우면 없음)")]
    public string switchSound = "ui_click";
    [Tooltip("스위치 판정 상자 크기 (패널 몸체 크기 대비 비율)")]
    [Range(0.2f, 1f)] public float switchScale = 0.6f;

    [Header("디버그 (Play 중 확인용)")]
    [Tooltip("이 패널이 복구하는 암전 (직접 연결 + 자동 연결)")]
    [SerializeField] List<ChaseBlackoutZone> zones = new List<ChaseBlackoutZone>();

    OpenablePart[] doors;
    Collider switchCollider;

    void Awake()
    {
        var deco = GetComponent<DecorativeOpenable>();
        if (deco != null) Destroy(deco);

        doors = GetComponentsInChildren<OpenablePart>(true);
        AutoFillZoneObjects();   // 에디터에서 못 채운 경우(패널/구역을 옮긴 뒤 등) 대비
        CollectZoneObjects();
        CreateSwitch();
    }

    // 에디터에서 컴포넌트를 붙이거나 값을 바꾸면 범위 안 구역을 채우고 디버그 목록에 반영
    void OnValidate() => RefreshInEditor();

    [ContextMenu("암전 구역 다시 찾기")]
    void RefreshNow() => RefreshInEditor();

    // 암전 중이고 문이 열렸을 때만 판정을 켠다 → 평소에는 패널 안쪽을 조준해도 문 닫기(E)를 가리지 않는다
    void Update()
    {
        if (switchCollider != null) switchCollider.enabled = IsDoorOpen() && AnyDark();
    }

    void CollectZoneObjects()
    {
        zones.Clear();
        if (zoneObjects == null) return;
        foreach (var go in zoneObjects)
            if (go != null)
                foreach (var z in go.GetComponentsInChildren<ChaseBlackoutZone>(true))
                    if (!zones.Contains(z)) zones.Add(z);
    }

    // ───────────────────────── 자동 연결 ─────────────────────────

    /// <summary>
    /// 이 패널 위치를 암전 상자에 포함하는 ChaseBlackoutZone 의 오브젝트를 zoneObjects 에 추가한다.
    /// 이미 있으면 건너뛴다. 추가한 게 있으면 true.
    /// </summary>
    bool AutoFillZoneObjects()
    {
        if (!gameObject.scene.IsValid()) return false;   // 프리팹 에셋 자체는 제외

        var list = new List<GameObject>();
        if (zoneObjects != null) list.AddRange(zoneObjects);
        bool changed = false;
        Vector3 pos = transform.position;

        foreach (var z in FindObjectsByType<ChaseBlackoutZone>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (z.gameObject.scene == gameObject.scene && z.IsInBlackout(pos) && !list.Contains(z.gameObject))
            { list.Add(z.gameObject); changed = true; }

        if (changed) zoneObjects = list.ToArray();
        return changed;
    }

    /// <summary>에디터 전용: 씬의 모든 패널이 범위 안 구역을 다시 찾는다. 구역 쪽 범위가 바뀌었을 때 호출.</summary>
    public static void RefreshAllInEditor()
    {
#if UNITY_EDITOR
        if (Application.isPlaying) return;
        // OnValidate 안에서 바로 찾으면 씬 로딩 중이라 일부가 안 잡힐 수 있어 한 프레임 미룬다
        UnityEditor.EditorApplication.delayCall += () =>
        {
            foreach (var b in FindObjectsByType<BlackoutBreaker>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                b.RefreshNowInEditor();
        };
#endif
    }

    void RefreshInEditor()
    {
#if UNITY_EDITOR
        if (Application.isPlaying) return;
        UnityEditor.EditorApplication.delayCall += RefreshNowInEditor;
#endif
    }

    void RefreshNowInEditor()
    {
#if UNITY_EDITOR
        if (this == null || Application.isPlaying) return;   // 그 사이 삭제됐거나 Play 시작
        if (!gameObject.scene.IsValid()) return;
        UnityEditor.Undo.RecordObject(this, "Auto Fill Blackout Zones");
        if (AutoFillZoneObjects())
        {
            UnityEditor.EditorUtility.SetDirty(this);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
        CollectZoneObjects();
#endif
    }

    // ───────────────────────── 스위치 ─────────────────────────

    void CreateSwitch()
    {
        // 패널 몸체(문짝이 아닌 렌더러)의 범위 안쪽에 Trigger 를 둔다
        Bounds b = default;
        bool has = false;
        foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r.GetComponentInParent<OpenablePart>() != null) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        if (!has)
        {
            Debug.LogWarning($"[BlackoutBreaker] {name}: 패널 몸체 렌더러를 못 찾았습니다.", this);
            return;
        }

        var go = new GameObject("BreakerSwitch");
        go.transform.SetParent(transform, true);
        go.transform.SetPositionAndRotation(b.center, Quaternion.identity);
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        Vector3 ls = go.transform.lossyScale;
        box.size = new Vector3(
            b.size.x * switchScale / Mathf.Max(0.0001f, Mathf.Abs(ls.x)),
            b.size.y * switchScale / Mathf.Max(0.0001f, Mathf.Abs(ls.y)),
            b.size.z * switchScale / Mathf.Max(0.0001f, Mathf.Abs(ls.z)));
        go.AddComponent<BreakerSwitch>().owner = this;
        switchCollider = box;
        box.enabled = false;
    }

    internal bool IsDoorOpen()
    {
        if (doors == null || doors.Length == 0) return true;   // 문 없는 패널이면 항상 열린 것으로
        foreach (var d in doors) if (d != null && d.IsOpen) return true;
        return false;
    }

    internal bool AnyDark()
    {
        if (GameProgress.EscapeUnlocked) return false;   // 모든 비콘 활성 후 전체 암전은 복구 불가
        foreach (var z in zones) if (z != null && z.IsDark) return true;
        return false;
    }

    internal string GetText() => IsDoorOpen() && AnyDark() ? prompt : null;

    internal void Use()
    {
        if (!IsDoorOpen() || !AnyDark()) return;
        foreach (var z in zones) if (z != null && z.IsDark) z.RequestRestore();   // 지금 꺼져 있는 구역만
        if (!string.IsNullOrEmpty(switchSound)) AudioManager.Play(switchSound, transform.position);
    }
}

/// <summary>BlackoutBreaker 가 런타임에 만드는 F 판정용 스위치. 줍기(F) 경로로 상호작용한다.</summary>
public class BreakerSwitch : MonoBehaviour, IInteractable, IPickupable
{
    internal BlackoutBreaker owner;

    public string GetInteractionText() => owner != null ? owner.GetText() : null;

    public void Interact(PlayerInteraction player)
    {
        if (owner != null) owner.Use();
    }
}
