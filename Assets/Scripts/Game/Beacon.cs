using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

/// <summary>
/// control_panel_00X 비콘. 배터리를 가지고 E → QTE → 성공 시에만 배터리를 삽입구에 고정하고 활성화.
/// 기존 PlayerInteraction의 IInteractable 경로를 그대로 사용한다.
/// QTE = 파이프 연결 퍼즐(BeaconPipeQte). 기존 원형 SkillCheckManager 는 아이템 상자 잠금(LootQteGate)용으로 남겨 둔다.
/// 퍼즐 취소(ESC) 시: 배터리/비콘/진행도/EscapeWall 모두 변화 없음 (E를 다시 눌러야 새 퍼즐).
/// </summary>
public class Beacon : MonoBehaviour, IInteractable
{
    [Header("Visual")]
    public Transform batterySlot;
    public Light statusLight;

    [Header("Escape wall (비어 있으면 씬에서 자동 탐색)")]
    public EscapeDoorController escapeWall;

    [Header("(구) 원형 스킬체크 참조 - 비콘은 더 이상 사용하지 않음 (아이템 상자 QTE 가 사용)")]
    public SkillCheckManager skillCheck;

    [Header("Tutorial (탈출 진행도 / EscapeWall 표시등에 포함하지 않음)")]
    [Tooltip("true = 튜토리얼 비콘. 비콘 개수(RequiredBeacons)와 EscapeWall 표시등에 들어가지 않는다.")]
    public bool isTutorial;
    [Tooltip("활성화 시 잠금을 풀 문. 시작 시 이 문을 잠근다.")]
    public DoorPair unlockDoor;
    [Tooltip("잠금 해제와 함께 문을 연다. false 면 잠금만 풀고 플레이어가 직접 연다.")]
    public bool openDoorOnUnlock = false;
    public string unlockedMessage = "DOOR UNLOCKED";

    PlayerInventory inv;
    bool qteRunning;

    public bool IsActivated { get; private set; }

    void Awake()
    {
        if (unlockDoor != null && !IsActivated) unlockDoor.Lock();
    }

    void OnEnable()
    {
        if (!isTutorial) GameProgress.RegisterBeacon();
    }

    void UnlockLinkedDoor()
    {
        if (unlockDoor == null) return;
        unlockDoor.Unlock();
        if (openDoorOnUnlock) unlockDoor.Open();
    }

    void Start() => ApplyVisual();

    public string GetInteractionText()
    {
        if (IsActivated) return "BEACON ONLINE";
        if (inv == null) inv = FindFirstObjectByType<PlayerInventory>();
        return inv != null && inv.HasItem(InventoryItemType.Battery)
            ? "[E] INSERT BATTERY"
            : "BATTERY REQUIRED";
    }

    public void Interact(PlayerInteraction player)
    {
        if (IsActivated || qteRunning || player == null || player.Inventory == null) return;

        // 배터리는 아직 소비하지 않는다 (보유 여부만 확인).
        if (!player.Inventory.HasItem(InventoryItemType.Battery))
        {
            player.Notify("BATTERY REQUIRED");
            return;
        }

        // 파이프 퍼즐 QTE: Beacon 이 명시적으로 Open 을 호출한다 (퍼즐은 자체 입력 없음).
        qteRunning = BeaconPipeQte.Instance.Open(() => OnQteSuccess(player), OnQteCancel);
        if (!qteRunning) Debug.LogWarning("[Beacon] 파이프 퍼즐 QTE 를 열 수 없습니다 (Resources/BeaconPipePuzzle 확인).");
    }

    // 사운드용 이벤트
    /// <summary>QTE 결과 (비콘, 성공 여부).</summary>
    public static event System.Action<Beacon, bool> AnyQteResult;
    /// <summary>배터리가 꽂히고 비콘이 활성화됐을 때.</summary>
    public static event System.Action<Beacon> AnyActivated;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { AnyQteResult = null; AnyActivated = null; }

    void OnQteFail()
    {
        qteRunning = false; // 진행 없음. 다시 E를 눌러야 새 QTE 시작.
        AnyQteResult?.Invoke(this, false);
    }

    /// <summary>퍼즐 취소(ESC)/강제 종료: 진행/배터리 변화 없음. 실패 사운드도 내지 않는다.</summary>
    void OnQteCancel() { qteRunning = false; }

    void OnQteSuccess(PlayerInteraction player)
    {
        qteRunning = false;
        AnyQteResult?.Invoke(this, true);
        if (IsActivated || player == null || player.Inventory == null) return;
        ActivateWithBattery(player);
    }

    /// <summary>QTE 성공 후의 실제 활성화 처리 (기존 로직 그대로).</summary>
    void ActivateWithBattery(PlayerInteraction player)
    {
        if (!player.Inventory.TryTakeItem(InventoryItemType.Battery, out GameObject battery))
        {
            player.Notify("BATTERY REQUIRED");
            return;
        }

        Insert(battery);
        IsActivated = true;
        ApplyVisual();
        AnyActivated?.Invoke(this);
        UnlockLinkedDoor();

        if (isTutorial)
        {
            player.Notify(unlockDoor != null ? unlockedMessage : "Beacon Activated", 1.5f);
            return;
        }

        GameProgress.ReportBeaconActivated();

        // 팀의 EscapeDoorController: 표시등 1개 켜기 (IsActivated로 한 번만 도달하므로 중복 증가 없음)
        if (escapeWall == null) escapeWall = FindFirstObjectByType<EscapeDoorController>();
        if (escapeWall != null) escapeWall.ActivateNext();
        player.Notify("Beacon Activated  " + GameProgress.ActiveBeacons + " / " + GameProgress.RequiredBeacons, 1.5f);
    }

    void Insert(GameObject battery)
    {
        if (battery == null) return;

        var pickup = battery.GetComponent<BatteryPickup>();
        if (pickup != null) Destroy(pickup);
        var rb = battery.GetComponent<Rigidbody>();
        if (rb != null) Destroy(rb);
        foreach (var c in battery.GetComponentsInChildren<Collider>(true)) c.enabled = false;

        Transform slot = batterySlot != null ? batterySlot : transform;
        battery.transform.SetParent(slot, false);
        battery.transform.localPosition = Vector3.zero;
        battery.transform.localRotation = Quaternion.identity;
        battery.SetActive(true);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// [테스트 전용 — Editor / Development Build 에서만 컴파일] F9 디버그 완료.
    /// 배터리/QTE 없이, ActivateWithBattery 와 같은 진행 상태 갱신(IsActivated, 상태등, GameProgress, EscapeWall 표시등)만 수행한다.
    /// </summary>
    void Update()
    {
        // [개발용] F5: 튜토리얼 비콘 즉시 클리어 (문 잠금 해제/NavMesh 차단 해제 포함, 메인 비콘 수/강제 어그로 영향 없음). 이미 완료됐으면 무시.
        if (!isTutorial || IsActivated) return;
        var kb = Keyboard.current;
        if (kb == null || !kb.f5Key.wasPressedThisFrame || GameMenuManager.MenuOpen || GameProgress.IsEnded) return;
        if (DebugComplete()) Debug.Log("[Beacon] F5: tutorial beacon skipped (debug)");
    }

    public bool DebugComplete()
    {
        if (IsActivated) return false;
        if (qteRunning) BeaconPipeQte.CancelActive();   // 이 비콘의 진행 중 퍼즐은 이벤트 없이 정리
        IsActivated = true;
        qteRunning = false;
        ApplyVisual();
        UnlockLinkedDoor();
        if (isTutorial) { AnyActivated?.Invoke(this); return true; }   // 튜토리얼 비콘은 진행도/EscapeWall 에 반영하지 않음
        GameProgress.ReportBeaconActivated();
        if (escapeWall == null) escapeWall = FindFirstObjectByType<EscapeDoorController>();
        if (escapeWall != null) escapeWall.ActivateNext();
        return true;
    }
#endif

    void ApplyVisual()
    {
        // 팀 원본 디스플레이 모델은 건드리지 않는다. 활성 표시는 상태등만 사용.
        if (statusLight != null) statusLight.enabled = IsActivated;
    }
}
