using DeadSignal.Audio;
using UnityEngine;

/// <summary>
/// 암전 복구용 전기 패널. elec_panel 프리팹 인스턴스 루트(OpenableFurniture 가 있는 오브젝트)에 붙인다.
///  - 장식용(DecorativeOpenable) 표시를 떼어 E 로 문을 열 수 있게 만든다.
///  - 패널 안쪽에 F 판정용 스위치(Trigger)를 만든다. 문이 열려 있고 연결된 구역이 암전 중일 때만
///    "[F] RESTORE POWER" 가 뜨고, F 를 누르면 구역의 불이 깜빡이다 확 켜진다.
/// </summary>
[DisallowMultipleComponent]
public class BlackoutBreaker : MonoBehaviour
{
    [Tooltip("이 패널로 복구할 ChaseBlackoutZone 오브젝트(empty)를 끌어다 넣는다. 여기 넣은 것(과 그 자식에 있는 구역)만 복구한다. " +
             "여러 구역을 묶은 부모 empty 를 넣어도 된다.")]
    public GameObject[] zoneObjects;

    [Header("디버그 (Play 중 확인용)")]
    [Tooltip("zoneObjects 에서 자동으로 찾은 복구 대상 구역")]
    [SerializeField] ChaseBlackoutZone[] zones;
    public string prompt = "[F] RESTORE POWER";
    [Tooltip("F 를 눌렀을 때 소리 (AudioManager 이름, 비우면 없음)")]
    public string switchSound = "ui_click";
    [Tooltip("스위치 판정 상자 크기 (패널 몸체 크기 대비 비율)")]
    [Range(0.2f, 1f)] public float switchScale = 0.6f;

    OpenablePart[] doors;
    Collider switchCollider;

    // 암전 중이고 문이 열렸을 때만 판정을 켠다 → 평소에는 패널 안쪽을 조준해도 문 닫기(E)를 가리지 않는다
    void Update()
    {
        if (switchCollider != null) switchCollider.enabled = IsDoorOpen() && AnyDark();
    }

    void Awake()
    {
        var deco = GetComponent<DecorativeOpenable>();
        if (deco != null) Destroy(deco);

        doors = GetComponentsInChildren<OpenablePart>(true);
        CollectZones();

        CreateSwitch();
    }

    /// <summary>zoneObjects 에 넣은 오브젝트(와 자식)의 ChaseBlackoutZone 만 모은다. 중복은 한 번만.</summary>
    void CollectZones()
    {
        CollectZonesQuiet();
        if (zones.Length == 0)
            Debug.LogWarning($"[BlackoutBreaker] {name}: 복구할 ChaseBlackoutZone 이 없습니다. Zone Objects 에 구역 오브젝트를 넣으세요.", this);
    }

    // 에디터에서 넣자마자 디버그 목록에 반영 (잘못 넣은 오브젝트 확인용)
    void OnValidate() => CollectZonesQuiet();

    void CollectZonesQuiet()
    {
        var list = new System.Collections.Generic.List<ChaseBlackoutZone>();
        if (zoneObjects != null)
            foreach (var go in zoneObjects)
                if (go != null)
                    foreach (var z in go.GetComponentsInChildren<ChaseBlackoutZone>(true))
                        if (!list.Contains(z)) list.Add(z);
        zones = list.ToArray();
    }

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
        if (zones == null) return false;
        foreach (var z in zones) if (z != null && z.IsDark) return true;
        return false;
    }

    internal string GetText() => IsDoorOpen() && AnyDark() ? prompt : null;

    internal void Use()
    {
        if (!IsDoorOpen() || !AnyDark()) return;
        foreach (var z in zones) if (z != null) z.RequestRestore();   // 내 구역만 (다른 패널 구역은 그대로)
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
