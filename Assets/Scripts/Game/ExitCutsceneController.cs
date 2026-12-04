using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 모든 비콘 활성화(GameProgress.EscapeUnlocked = 활성 >= 필요 개수, 개수 하드코딩 없음) 시
/// 탈출구 컷씬을 한 번만 재생: 조작 잠금 → ExitCutsceneCamera → 닫힌 EscapeWall/EXIT → EscapeWall 개방(기존 EscapeDoorController 재사용)
/// → 열린 출구 → 플레이어 카메라 복귀 → 조작 재개.
///  - 입력 잠금: 기존 FirstPersonController.SetControlsEnabled(false)(이동/시선/손전등/R) + PlayerInteraction.SetInteractionEnabled(false)(E/F/슬롯).
///    ESC 는 GameMenuManager.CanPause 가 IsPlaying 을 보고 막는다. Time.timeScale 은 건드리지 않는다.
///  - 몬스터: 컷씬 동안 MonsterChase 비활성(추적/공격/PlayerCaughtSequence 발생 불가) + NavMeshAgent 정지, 종료 시 복구.
///  - Clear 는 건드리지 않음 (EscapeZone 통과 시에만 기존대로).
/// 씬에 ExitCutscene 오브젝트로 배치(ExitCutsceneCamera 참조). 카메라/문 참조가 비어 있으면 자동 탐색.
///
/// 이후 플레이어가 출구 앞 트리거 선(triggerDistance)을 넘으면 탈출 워크아웃: 조작 잠금 + 게임 HUD 숨김 → 출구 쪽으로 회전 → 1인칭 자동 이동
/// → 문 통과 + 암전 → ESCAPED / CLEAR (게임 HUD 는 씬을 다시 불러올 때까지 숨김).
/// 엔딩 시작부터 플레이어는 무적: 몬스터를 제거(비활성화)하고 포획/부상/Game Over 를 차단한다 (씬 재시작이 초기화).
/// </summary>
public class ExitCutsceneController : MonoBehaviour
{
    public static bool IsPlaying { get; private set; }
    /// <summary>탈출 컷씬이 끝나 조작이 돌아왔는지 (컷씬 불가로 건너뛴 경우도 true). 마지막 비콘의 강제 어그로는 이 뒤에 건다.</summary>
    public static bool Finished { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { IsPlaying = false; Finished = false; }

    public Camera cutsceneCamera;
    public EscapeDoorController escapeWall;

    [Header("Timing (초)")]
    public float fadeTime = 0.2f;
    [Tooltip("페이드 인 후 닫힌 문을 보여주는 시간.")]
    public float closedHold = 0.5f;
    [Tooltip("문이 완전히 열린 뒤 보여주는 시간.")]
    public float openHold = 1.0f;
    [Tooltip("EscapeWall 개방 시간. EscapeDoorController.openDuration 에 적용(컷씬에 맞춰 약 3초).")]
    public float doorOpenDuration = 3.0f;

    [Header("Cinematic Camera (ExitCutsceneCamera 의 배치 위치가 시작점)")]
    [Tooltip("문이 열리는 동안 EscapeWall 쪽으로 천천히 접근하는 거리(m).")]
    public float dollyDistance = 1.2f;
    [Tooltip("종료 시선: 0 = 문 중앙, 1 = EXIT 표지. 약한 회전용.")]
    [Range(0f, 1f)] public float endAimTowardExit = 0.45f;
    [Tooltip("시작 시선이 문 중앙에서 옆으로 비켜 있는 거리(m). 접근하며 중앙으로 정렬되는 약한 패닝.")]
    public float startAimSideOffset = 1.2f;

    [Header("HUD")]
    [Tooltip("컷씬 중 숨길 Gameplay HUD 캔버스(Screen Space). 비어 있으면 씬의 루트 캔버스를 자동 수집(Fade 캔버스 제외).")]
    public bool hideHudDuringCutscene = true;

    [Header("탈출 워크아웃 (출구 앞 트리거 → 1인칭 자동 이동 → CLEAR)")]
    [Tooltip("출구 문에서 트리거 선까지의 거리(m). Scene View 에서 컨트롤러를 선택하면 초록 선으로 보인다.")]
    public float triggerDistance = 8f;
    [Tooltip("트리거 선의 반폭(m). 출구 앞 로비 폭을 덮는다.")]
    public float triggerHalfWidth = 7.5f;
    [Tooltip("걷기 전 출구 쪽으로 돌아보는 최소 시간(초).")]
    public float turnTime = 1.4f;
    [Tooltip("자동 이동 속도(m/s): 경로가 짧을수록 min, 길수록 max (4m → 12m). 플레이어 이동 속도와 무관.")]
    public float cutsceneWalkSpeedMin = 1.5f;
    public float cutsceneWalkSpeedMax = 2.0f;
    [Tooltip("문 앞 정렬 지점: 문에서 안쪽으로 이만큼.")]
    public float approachDistance = 2f;
    [Tooltip("걸음이 끝나는 지점: 문을 지나 바깥으로 이만큼.")]
    public float exitDistance = 1.35f;
    [Tooltip("두 걸음의 거리(m). 걸음 박자/흔들림 주기.")]
    public float strideLength = 2f;
    public float bobAmplitude = 0.03f;
    public string stepSound = "plr_step_walk";

    bool played;
    bool walkedOut;
    bool endingStarted;
    bool entryArmed = true;   // 유령 모드를 쓴 뒤에는 트리거 밖에 한 번 나갔다가 들어와야 발동
    EscapeZone exitZone;
    FirstPersonController player;
    Image fade;
    Canvas fadeCanvas;
    readonly System.Collections.Generic.List<Canvas> hiddenCanvases = new System.Collections.Generic.List<Canvas>();

    void Awake()
    {
        Finished = false;   // 씬 재시작 시 초기화
        IsPlaying = false;
        exitZone = FindFirstObjectByType<EscapeZone>();
        if (escapeWall == null) escapeWall = FindFirstObjectByType<EscapeDoorController>();
        if (escapeWall != null) escapeWall.deferOpen = true;   // 컷씬이 개방 시점을 제어
        if (cutsceneCamera != null) cutsceneCamera.enabled = false;
    }

    void OnEnable() => GameProgress.Changed += OnProgress;

    void OnDisable()
    {
        GameProgress.Changed -= OnProgress;
        EyeDamageEffect.Unsuppress(this);
        endingStarted = false;
        ShowHud();
        IsPlaying = false;
    }

    void Update() => CheckExitTrigger();

    void LateUpdate()
    {
        if (!endingStarted) return;
        HideVisibleCanvases();               // 엔딩 중에 새로 생기거나 다시 켜진 게임 UI 도 숨긴다
        if (!GameProgress.IsEnded) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
    }

    void OnProgress()
    {
        if (played || !GameProgress.EscapeUnlocked) return;
        played = true;                       // 두 번 재생 금지
        StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        yield return null;                   // Beacon 이 마지막 표시등(ActivateNext)을 켠 뒤부터 시작

        // 잡힘 연출 중이면 끝날 때까지 대기 (조작 상태 충돌 방지)
        while (PlayerCaughtSequence.IsRunning) yield return null;

        if (GameProgress.IsEnded || cutsceneCamera == null || escapeWall == null)
        {
            // 안전장치: 컷씬 불가 시에도 문은 연다 (진행 불능 방지)
            if (escapeWall != null) { escapeWall.openDelay = 0.5f; escapeWall.OpenNow(); }
            Finished = true;
            yield break;
        }

        IsPlaying = true;
        EyeDamageEffect.Suppress(this);   // 컷씬 화면에는 플레이어 눈 손상 효과(UI/후처리)를 적용하지 않는다
        var fpc = FindFirstObjectByType<FirstPersonController>();
        var pi = FindFirstObjectByType<PlayerInteraction>();
        bool hadControls = fpc != null && fpc.ControlsEnabled;
        bool hadInteraction = pi != null && pi.InteractionEnabled;
        Camera playerCam = fpc != null && fpc.playerCamera != null ? fpc.playerCamera : Camera.main;

        // 0.0s: 조작 잠금 + 몬스터 정지
        if (fpc != null) fpc.SetControlsEnabled(false);
        if (pi != null) pi.SetInteractionEnabled(false);
        var monsters = FindObjectsByType<MonsterChase>(FindObjectsSortMode.None);
        var wasEnabled = new bool[monsters.Length];
        for (int i = 0; i < monsters.Length; i++)
        {
            wasEnabled[i] = monsters[i].enabled;
            monsters[i].enabled = false;
            var ag = monsters[i].GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (ag != null && ag.enabled && ag.isOnNavMesh) { ag.isStopped = true; ag.velocity = Vector3.zero; }
        }
        // Monster 2 (Hound) 도 정지: 컷씬 동안 추격/이동하지 않게
        var hounds = FindObjectsByType<MonsterHoundAI>(FindObjectsSortMode.None);
        var houndWasEnabled = new bool[hounds.Length];
        for (int i = 0; i < hounds.Length; i++)
        {
            houndWasEnabled[i] = hounds[i].enabled;
            hounds[i].enabled = false;
            var ag = hounds[i].GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (ag != null && ag.enabled && ag.isOnNavMesh) { ag.isStopped = true; ag.velocity = Vector3.zero; }
        }

        EnsureFade();
        yield return Fade(0f, 1f);                       // 암전
        if (hideHudDuringCutscene) HideHud();            // 표시 여부만 끈다 (삭제/재생성 없음)
        if (playerCam != null) playerCam.enabled = false;
        cutsceneCamera.enabled = true;
        SetupCameraMove();
        yield return Fade(1f, 0f);                       // 컷씬 카메라 화면
        StartCoroutine(MoveCamera(closedHold + doorOpenDuration));   // 닫힌 문 → 개방 동안 천천히 접근

        yield return new WaitForSeconds(closedHold);     // 닫힌 문 + EXIT

        escapeWall.openDelay = 0f;
        escapeWall.openDuration = doorOpenDuration;
        escapeWall.OpenNow();                            // 기존 EscapeWall 개방 로직 재사용
        float guard = doorOpenDuration + 3f;
        while (!escapeWall.IsOpen && guard > 0f) { guard -= Time.deltaTime; yield return null; }

        yield return new WaitForSeconds(openHold);       // 열린 출구

        yield return Fade(0f, 1f);
        cutsceneCamera.enabled = false;
        if (playerCam != null) playerCam.enabled = true;
        ShowHud();

        // 조작 재개 + 몬스터 복구 (Clear 는 EscapeZone 이 담당 — 여기서는 처리하지 않음)
        if (fpc != null && hadControls) fpc.SetControlsEnabled(true);
        if (pi != null && hadInteraction) pi.SetInteractionEnabled(true);
        for (int i = 0; i < monsters.Length; i++)
        {
            if (monsters[i] == null) continue;
            monsters[i].enabled = wasEnabled[i];
            var ag = monsters[i].GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (ag != null && ag.enabled && ag.isOnNavMesh) ag.isStopped = false;
        }
        for (int i = 0; i < hounds.Length; i++)
        {
            if (hounds[i] == null) continue;
            hounds[i].enabled = houndWasEnabled[i];
            var ag = hounds[i].GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (ag != null && ag.enabled && ag.isOnNavMesh) ag.isStopped = false;
        }
        IsPlaying = false;
        Finished = true;     // → BeaconForcedAggro 가 이제 10초 강제 어그로를 건다
        EyeDamageEffect.Unsuppress(this);
        yield return Fade(1f, 0f);
    }

    // ───────────────────────── 탈출 워크아웃 ─────────────────────────

    /// <summary>문 중앙(바닥), 바깥 방향, 좌우 방향. 두 문짝은 대칭으로 밀리므로 개방 여부와 무관하다.</summary>
    bool TryGetExitFrame(out Vector3 door, out Vector3 outward, out Vector3 lateral)
    {
        door = outward = lateral = Vector3.zero;
        if (escapeWall == null || escapeWall.doorLeft == null || escapeWall.doorRight == null) return false;
        door = (escapeWall.doorLeft.position + escapeWall.doorRight.position) * 0.5f;
        lateral = escapeWall.doorRight.position - escapeWall.doorLeft.position;
        lateral.y = 0f;
        if (lateral.sqrMagnitude < 0.001f) return false;
        lateral.Normalize();
        outward = Vector3.Cross(Vector3.up, lateral);
        var zoneCollider = exitZone != null ? exitZone.GetComponent<Collider>() : null;
        if (zoneCollider != null && Vector3.Dot(zoneCollider.bounds.center - door, outward) < 0f) outward = -outward;
        return true;
    }

    void CheckExitTrigger()
    {
        if (walkedOut || !GameProgress.EscapeUnlocked || GameProgress.IsEnded) return;
        if (player == null) player = FindFirstObjectByType<FirstPersonController>();
        if (player == null || !TryGetExitFrame(out Vector3 door, out Vector3 outward, out Vector3 lateral)) return;

        Vector3 delta = player.transform.position - door;
        float along = -Vector3.Dot(delta, outward);   // + = 건물 안쪽
        bool inside = along >= -0.2f && along <= triggerDistance
                      && Mathf.Abs(Vector3.Dot(delta, lateral)) <= triggerHalfWidth && Mathf.Abs(delta.y) < 1.5f;

        if (GhostState.Active) { entryArmed = false; return; }
        if (!entryArmed) { entryArmed = !inside; return; }
        if (!inside || !Finished || IsPlaying) return;
        if (PlayerCaughtSequence.IsRunning || Monster2ReleaseSequence.IsPlaying || TutorialMonsterIntroSequence.IsPlaying) return;
        if (PlayerHide.IsPlayerHiding || GameMenuManager.MenuOpen || Time.timeScale <= 0f || !player.ControlsEnabled) return;
        if (!TryBuildWalkPath(player.transform.position, door, outward, lateral, out var path)) return;

        walkedOut = true;                    // 두 번 재생 금지
        StartCoroutine(WalkOut(path, door, outward));
    }

    /// <summary>현재 위치 → (NavMesh 로 가구를 돌아) 문 앞 정렬 지점 → 문 밖. 높이는 플레이어 현재 높이 유지.</summary>
    bool TryBuildWalkPath(Vector3 from, Vector3 door, Vector3 outward, Vector3 lateral, out System.Collections.Generic.List<Vector3> path)
    {
        path = new System.Collections.Generic.List<Vector3> { from };
        float along = -Vector3.Dot(from - door, outward);
        bool alreadyAligned = along <= approachDistance + 0.3f && Mathf.Abs(Vector3.Dot(from - door, lateral)) <= 0.6f;
        if (!alreadyAligned)
        {
            Vector3 approach = door - outward * approachDistance;
            if (!UnityEngine.AI.NavMesh.SamplePosition(from, out var a, 2f, UnityEngine.AI.NavMesh.AllAreas)) return false;
            if (!UnityEngine.AI.NavMesh.SamplePosition(approach, out var b, 1.5f, UnityEngine.AI.NavMesh.AllAreas)) return false;
            var nav = new UnityEngine.AI.NavMeshPath();
            if (!UnityEngine.AI.NavMesh.CalculatePath(a.position, b.position, UnityEngine.AI.NavMesh.AllAreas, nav)
                || nav.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) return false;
            for (int i = 1; i < nav.corners.Length - 1; i++) path.Add(nav.corners[i]);
            path.Add(approach);
        }
        path.Add(door + outward * exitDistance);
        for (int i = 1; i < path.Count; i++) { var p = path[i]; p.y = from.y; path[i] = p; }
        return PathLength(path) < triggerDistance * 4f;   // 지나치게 도는 경로는 사용하지 않는다
    }

    static float PathLength(System.Collections.Generic.List<Vector3> path)
    {
        float d = 0f;
        for (int i = 1; i < path.Count; i++) d += Vector3.Distance(path[i - 1], path[i]);
        return d;
    }

    static Vector3 PointAt(System.Collections.Generic.List<Vector3> path, float s)
    {
        for (int i = 1; i < path.Count; i++)
        {
            float seg = Vector3.Distance(path[i - 1], path[i]);
            if (s <= seg) return Vector3.Lerp(path[i - 1], path[i], seg > 0f ? s / seg : 1f);
            s -= seg;
        }
        return path[path.Count - 1];
    }

    /// <summary>엔딩 시작: 무적(IsPlaying), 조작/일시정지 차단, 몬스터 제거, 게임 HUD 숨김. 씬을 다시 불러올 때까지 유지된다.</summary>
    void BeginEnding()
    {
        walkedOut = true;
        IsPlaying = true;
        endingStarted = true;
        EyeDamageEffect.Suppress(this);

        if (player == null) player = FindFirstObjectByType<FirstPersonController>();
        var pi = FindFirstObjectByType<PlayerInteraction>();
        if (player != null)
        {
            player.SetControlsEnabled(false);
            var cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;  // 정해진 경로를 그대로 따라간다 (문 밖에는 바닥이 없다)
        }
        if (pi != null) pi.SetInteractionEnabled(false);
        RemoveMonsters();

        EnsureFade();
        HideHud();
    }

    /// <summary>워크아웃을 거치지 않고 EscapeZone 에 도달한 경우의 엔딩. 한 번만 실행.</summary>
    public void PlayEnding()
    {
        if (walkedOut || GameProgress.IsEnded || PlayerCaughtSequence.IsRunning) return;   // 먼저 시작된 포획 연출과 겹치지 않는다
        BeginEnding();
        StartCoroutine(EndFromZone());
    }

    IEnumerator EndFromZone()
    {
        yield return Fade(0f, 1f);
        yield return ShowClear();
    }

    /// <summary>검은 화면에서 바로 기존 ESCAPED / CLEAR 화면 (EndingCanvas 는 숨기지 않았다).</summary>
    IEnumerator ShowClear()
    {
        SetFade(1f);
        GameProgress.TriggerEscape();
        yield return Fade(1f, 0f);
    }

    IEnumerator WalkOut(System.Collections.Generic.List<Vector3> path, Vector3 door, Vector3 outward)
    {
        BeginEnding();
        Debug.Log("[ExitCutscene] walk-out start");

        var fpc = player;
        Camera cam = fpc.playerCamera != null ? fpc.playerCamera : Camera.main;
        if (!escapeWall.IsOpen) { escapeWall.openDelay = 0f; escapeWall.openDuration = doorOpenDuration; escapeWall.OpenNow(); }

        float length = PathLength(path);
        const float lookAhead = 2.5f;

        // 1) 출구 쪽으로 자연스럽게 회전
        float startYaw = fpc.transform.eulerAngles.y;
        float startPitch = fpc.LookPitch;
        Vector3 firstDir = PointAt(path, lookAhead) - path[0];
        float firstYaw = Mathf.Atan2(firstDir.x, firstDir.z) * Mathf.Rad2Deg;
        float turn = Mathf.Max(turnTime, Mathf.Abs(Mathf.DeltaAngle(startYaw, firstYaw)) / 60f);
        float t = 0f;
        while (t < turn)
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / turn));
            fpc.transform.rotation = Quaternion.Euler(0f, Mathf.LerpAngle(startYaw, firstYaw, k), 0f);
            fpc.SetLookPitch(Mathf.Lerp(startPitch, 0f, k));
            yield return null;
        }

        float guard = doorOpenDuration + 3f;
        while (!escapeWall.IsOpen && guard > 0f) { guard -= Time.deltaTime; yield return null; }

        // 2) 1인칭 자동 이동: 출구를 지나며 암전
        Vector3 camBase = cam != null ? cam.transform.localPosition : Vector3.zero;
        float walkSpeed = Mathf.Lerp(cutsceneWalkSpeedMin, cutsceneWalkSpeedMax, Mathf.InverseLerp(4f, 12f, length));
        float s = 0f, speed = 0f, yaw = firstYaw, yawVelocity = 0f, stride = 0.5f;
        Debug.Log("[ExitCutscene] path " + length.ToString("F1") + "m @ " + walkSpeed.ToString("F2") + "m/s");
        while (s < length)
        {
            float dt = Time.deltaTime;
            speed = Mathf.MoveTowards(speed, walkSpeed, walkSpeed / 1.0f * dt);
            // 터벅터벅: 발을 딛는 순간(stride 정수) 살짝 느려지고 그 사이에 앞으로 나아간다 (평균 속도는 같음)
            float advance = speed * (1f - 0.22f * Mathf.Cos(stride * Mathf.PI * 2f)) * dt;
            s = Mathf.Min(length, s + advance);

            float w = Mathf.Min(0.6f, Mathf.Min(s, length - s));   // 모서리를 둥글게 (양 끝에서는 0 → 위치가 튀지 않음)
            Vector3 pos = (PointAt(path, s - w) + PointAt(path, s) + PointAt(path, s + w)) / 3f;
            fpc.transform.position = pos;

            Vector3 aim = s + lookAhead < length ? PointAt(path, s + lookAhead) : path[path.Count - 1] + outward * (s + lookAhead - length);
            Vector3 dir = aim - pos;
            yaw = Mathf.SmoothDampAngle(yaw, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, ref yawVelocity, 0.45f, 70f);
            fpc.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            float before = stride;
            stride += advance / Mathf.Max(0.1f, strideLength * 0.5f);
            if (Mathf.FloorToInt(stride) != Mathf.FloorToInt(before) && !string.IsNullOrEmpty(stepSound))
                DeadSignal.Audio.AudioManager.Play(stepSound, fpc.transform);
            // 딛는 순간 가장 낮다. 출발/감속 중에는 속도에 비례해 약해진다.
            float bob = -Mathf.Cos(stride * Mathf.PI * 2f) * bobAmplitude * Mathf.Clamp01(speed / walkSpeed);
            if (cam != null) cam.transform.localPosition = camBase + Vector3.up * bob;

            float inward = -Vector3.Dot(pos - door, outward);
            SetFade(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.9f, -exitDistance * 0.9f, inward)));
            yield return null;
        }
        SetFade(1f);
        if (cam != null) cam.transform.localPosition = camBase;

        // 3) 기존 CLEAR 화면
        yield return ShowClear();
    }

    /// <summary>
    /// 엔딩 이후 몬스터는 필요 없다: 추격을 해제(추격 BGM/화면 효과 종료)한 뒤 오브젝트째 비활성화한다.
    /// AI/돌진/캐비넷 추적/스턴 회복 코루틴/콜라이더/모델이 모두 멈춰 늦은 공격 판정이나 경로 겹침이 없다. 씬 재시작이 초기화.
    /// </summary>
    static void RemoveMonsters()
    {
        foreach (var m in FindObjectsByType<MonsterChase>(FindObjectsSortMode.None)) { m.ForgetPlayer(); m.gameObject.SetActive(false); }
        foreach (var h in FindObjectsByType<MonsterHoundAI>(FindObjectsSortMode.None)) { h.ForgetPlayer(); h.gameObject.SetActive(false); }
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (exitZone == null) exitZone = FindFirstObjectByType<EscapeZone>();
        if (escapeWall == null) escapeWall = FindFirstObjectByType<EscapeDoorController>();
        if (!TryGetExitFrame(out Vector3 door, out Vector3 outward, out Vector3 lateral)) return;
        Gizmos.color = Color.green;
        Vector3 c = door - outward * triggerDistance + Vector3.up * 0.1f;
        Gizmos.DrawLine(c - lateral * triggerHalfWidth, c + lateral * triggerHalfWidth);
        Gizmos.DrawLine(c, door + outward * exitDistance + Vector3.up * 0.1f);
    }
#endif

    // ───────────────────────── Cinematic camera ─────────────────────────

    Vector3 camP0, camP1;
    Quaternion camR0, camR1;

    void SetupCameraMove()
    {
        Transform ct = cutsceneCamera.transform;
        camP0 = ct.position;

        // 문 중앙(닫힌 상태의 두 문짝 중간) / EXIT 표지
        Vector3 doorCenter = escapeWall.transform.position + Vector3.up * 1.5f;
        if (escapeWall.doorLeft != null && escapeWall.doorRight != null)
        {
            doorCenter = (escapeWall.doorLeft.position + escapeWall.doorRight.position) * 0.5f;
            doorCenter.y = Mathf.Max(doorCenter.y, 1.4f);
        }
        Vector3 exitPos = doorCenter + Vector3.up * 1.1f;
        var sign = FindFirstObjectByType<ExitSign>();
        if (sign != null) exitPos = sign.transform.position;

        // 접근: 수평으로 문 쪽 dollyDistance, 높이는 그대로 (크게 날지 않는다)
        Vector3 flat = doorCenter - camP0; flat.y = 0f;
        camP1 = camP0 + flat.normalized * dollyDistance;

        Vector3 aimEnd = Vector3.Lerp(doorCenter, exitPos, endAimTowardExit);
        // 시작 시선은 문 중앙에서 옆(왼쪽)으로 살짝 비켜 주변 공간을 보여주고, 접근하면서 문/EXIT 쪽으로 천천히 정렬 (약한 패닝).
        Vector3 right = Vector3.Cross(Vector3.up, flat.normalized);
        Vector3 aimStart = doorCenter - right * startAimSideOffset;
        camR0 = Quaternion.LookRotation(aimStart - camP0, Vector3.up);
        camR1 = Quaternion.LookRotation(aimEnd - camP1, Vector3.up);

        ct.SetPositionAndRotation(camP0, camR0);
    }

    // 개방이 끝나는 시점에 속도 0 으로 도착 (SmoothStep) → 열린 출구를 보여주는 구간에서는 거의 정지.
    IEnumerator MoveCamera(float duration)
    {
        float t = 0f;
        Transform ct = cutsceneCamera.transform;
        while (t < duration)
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, duration)));
            ct.SetPositionAndRotation(Vector3.Lerp(camP0, camP1, k), Quaternion.Slerp(camR0, camR1, k));
            yield return null;
        }
        ct.SetPositionAndRotation(camP1, camR1);
    }

    // ───────────────────────── HUD ─────────────────────────

    void HideHud()
    {
        hiddenCanvases.Clear();
        HideVisibleCanvases();
    }

    void HideVisibleCanvases()
    {
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!c.isRootCanvas || c == fadeCanvas || c == GameProgress.EndingCanvas || !c.enabled) continue;
            if (c.renderMode == RenderMode.WorldSpace) continue;
            c.enabled = false;
            hiddenCanvases.Add(c);
        }
    }

    void ShowHud()
    {
        foreach (var c in hiddenCanvases)
            if (c != null) c.enabled = true;
        hiddenCanvases.Clear();
    }

    IEnumerator Fade(float from, float to)
    {
        float t = 0f;
        while (t < fadeTime)
        {
            t += Time.deltaTime;
            SetFade(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / Mathf.Max(0.01f, fadeTime))));
            yield return null;
        }
        SetFade(to);
    }

    void SetFade(float a)
    {
        if (fade == null) return;
        fade.color = new Color(0f, 0f, 0f, a);
        fade.gameObject.SetActive(a > 0.001f);
    }

    void EnsureFade()
    {
        if (fade != null) return;
        var go = new GameObject("ExitCutsceneFade", typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        var c = go.GetComponent<Canvas>();
        fadeCanvas = c;
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 5000;
        var img = new GameObject("Black", typeof(RectTransform), typeof(Image));
        img.transform.SetParent(go.transform, false);
        fade = img.GetComponent<Image>();
        fade.raycastTarget = false;
        var rt = fade.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        SetFade(0f);
    }
}
