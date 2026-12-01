using System.Collections;
using System.Collections.Generic;
using DeadSignal.Audio;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>
/// 시작 방(튜토리얼 방)의 잠금 해제된 문(DoorPair)을 플레이어가 열 때 한 번만 실행되는 인트로 시퀀스.
/// 1) 씬 시작 시 Monster_1을 문 밖 ~14.5m 복도에 배치하고 HospitalCorpse를 먹는 애니메이션(Eat) 루프로 고정한다.
/// 2) 플레이어가 문을 열면 조작을 잠그고 문 밖으로 몇 발자국 걸어 나간 뒤,
///    전용 근접 컷신 카메라(IntroCutsceneCamera)로 전환해 시체를 먹는 장면에 초점을 맞춘다.
/// 3) 시체 식사 감상 도중 뒤쪽 튜토리얼 문이 닫히고 잠긴다(door_close).
/// 4) 1인칭 시점으로 돌아와 놀란 플레이어가 다시 방으로 들어가려 뒤돌아 문 앞으로 가지만,
///    문이 닫혀 있어 열려고 시도(door_locked + 카메라 덜컹임)하다 그 소리에 Monster_1이 반응(en1_hear)한다.
/// 5) 소리를 듣고 놀라 Monster_1 쪽을 돌아본 직후 기존 근접 컷신 카메라로 전환해
///    Monster_1이 고개를 들어 노려보고(EatToAlert) 곧바로 포효(Roar)하며 붉은 변색·추격 BGM·조명 점멸·진동이 터진다.
/// 6) 포효 절정 감상 직후(추격 시작 약 0.5초 전) 플레이어 1인칭 시점으로 전환하며 조작을 즉시 해제하고,
///    잠시 뒤 Monster_1이 Run 추격을 시작한다(추격 중 튜토리얼 문 잠금 유지, 추격 종료·부활 시 잠금 해제).
/// </summary>
[DefaultExecutionOrder(-50)]
public class TutorialMonsterIntroSequence : MonoBehaviour
{
    public static bool IsPlaying { get; private set; }
    /// <summary>포효 위협 구간 동안 MusicSounds 가 즉시 추격 BGM 을 시작하도록 알리는 플래그.</summary>
    public static bool IsThreatMusicActive { get; private set; }

    [Header("참조 (비어 있으면 자동 탐색)")]
    [Tooltip("잠금 해제 후 열어 나갈 튜토리얼 문 (기본: isTutorial=true 인 Beacon 의 unlockDoor).")]
    public DoorPair tutorialDoor;
    public MonsterChase monster;
    [Tooltip("Monster_1 이 먹고 있는 시체 오브젝트.")]
    public GameObject corpseObject;
    [Tooltip("시체를 먹는 장면 위를 비추는 보조 조명 (선택).")]
    public Light corridorSpotLight;
    [Tooltip("문 밖 복도 천장등 위치에서 닫힌 튜토리얼 문을 비추는 보조 점조명 (비어 있으면 런타임 자동 생성).")]
    public Light doorCorridorLight;
    public bool createDoorCorridorLight = true;
    public float doorCorridorLightIntensity = 3.0f;
    public float doorCorridorLightRange = 7.5f;
    [Tooltip("식사·포효를 가까이서 비출 전용 컷신 카메라 (Monster2CutsceneCamera 방식).")]
    public Camera cutsceneCamera;

    [Header("배치 (비어 있으면 기본 복도 좌표 사용)")]
    public Transform monsterEatPoint;
    [Tooltip("플레이어 자동 전진 방향 기준 문 밖 약 14.5m 지점.")]
    public Vector3 defaultEatPosition = new Vector3(27.00f, 0.06f, -0.10f);
    public float defaultEatYaw = 240f;
    [Tooltip("Monster_1 기준 시체 로컬 오프셋 (Blender 정렬 기준 +Z 0.90m).")]
    public Vector3 corpseLocalOffset = new Vector3(0f, 0f, 0.90f);
    public float corpseLocalYaw = 18f;

    [Header("근접 컷신 카메라 구도")]
    [Tooltip("체크 시 씬의 cutsceneCamera 위치 대신 Monster/Corpse 기준 고정 복도 근접 좌표로 배치.")]
    public bool autoPlaceCamera = false;
    public float cutsceneFov = 48f;
    [Tooltip("식사 감상 구간 동안 카메라가 몬스터 쪽으로 천천히 다가가는 거리(m).")]
    public float closeupPushDistance = 0.45f;
    [Tooltip("포효 시 입을 벌리고 울부짖는 얼굴에 초점을 맞추기 위한 FOV 변화(음수 = 클로즈업 줌인).")]
    public float roarFovPunch = -8f;

    [Header("연출 타이밍 (초)")]
    [Tooltip("문이 열리기 시작하며 플레이어가 문 중앙으로 정렬되는 시간.")]
    public float doorAlignTime = 0.25f;
    [Tooltip("문 밖으로 몇 발자국 자동으로 걸어 나가는 시간.")]
    public float autoWalkDuration = 1.05f;
    [Tooltip("문 중심 너머 복도로 걸어 나가는 거리(m).")]
    public float walkOutBeyondDoor = 1.95f;
    [Tooltip("근접 카메라에서 시체를 먹는 장면을 초점 맞춰 바라보는 시간.")]
    public float eatCloseupDuration = 3.05f;
    [Tooltip("Eat -> EatToAlert 로 고개를 들고 플레이어 쪽으로 몸을 돌리는 시간.")]
    public float eatAlertDuration = 0.50f;
    [Tooltip("Roar 포효 클립 전체 재생 시간(초). 클로즈업 감상 + 시점 복귀 후 여유 합계.")]
    public float roarTotalDuration = 2.30f;
    [Tooltip("포효가 끝나 추격이 시작되기 직전, 플레이어 시점으로 미리 복귀·조작 해제하는 리드 시간(초).")]
    public float roarReturnLeadTime = 0.50f;
    [Tooltip("자동 전진 중 발소리 간격(초).")]
    public float footstepInterval = 0.34f;
    [Tooltip("자동 전진 중 시선 흔들림 진폭(m).")]
    public float walkBobAmplitude = 0.030f;

    [Header("닫힌 문 확인 / 발각 추가 연출")]
    [Tooltip("시체 식사 클로즈업 감상 시작 후 뒤쪽 튜토리얼 문이 닫히고 잠기는 시점(초).")]
    public float doorCloseDelayInCloseup = 1.35f;
    [Tooltip("닫힌 문 앞에서 열기를 시도할 때 문 중심으로부터 떨어져 설 거리(m).")]
    public float doorTryDistance = 1.00f;
    [Tooltip("식사 클로즈업 후 1인칭 복귀 직후 뒤돌기 전 짧은 정지 시간(초).")]
    public float postCloseupFirstPersonHold = 0.18f;
    [Tooltip("뒤돌아 닫힌 문 앞으로 다가가는 시간(초).")]
    public float returnToDoorDuration = 0.72f;
    [Tooltip("닫힌 문을 열려고 시도하며 잠긴 손잡이 소리가 나는 전체 시간(초).")]
    public float tryOpenDoorDuration = 1.28f;
    [Tooltip("문 열기 시도 중 1차/2차 잠긴 문 소리가 나는 상대 시점(초).")]
    public float firstRattleTime = 0.16f;
    public float secondRattleTime = 0.62f;
    [Tooltip("2차 시도 직후 Monster_1 이 소리를 듣고(en1_hear) 반응하는 지연 시간(초).")]
    public float hearReactionDelayAfterSecondRattle = 0.24f;
    [Tooltip("문 열기 실패 시 카메라 덜컹임 진폭(m) 및 기울기(도).")]
    public float doorTryShakeAmplitude = 0.022f;
    public float doorTryShakeRoll = 1.6f;
    [Tooltip("몬스터 반응 소리를 듣고 놀라 Monster_1 쪽으로 급히 고개를 돌리는 시간(초).")]
    public float turnBackToMonsterDuration = 0.45f;
    [Tooltip("1인칭으로 복도 끝 Monster_1 을 바라본 뒤 근접 컷신(EatToAlert+Roar)으로 넘어가기 전 정지 시간(초).")]
    public float monsterGlanceHold = 0.20f;

    [Header("추격 개시 시청각 연출")]
    [Tooltip("포효 시작 후 실제 포효음/BGM/점멸이 터지는 애니메이션 오프셋(초, 일어서는 정점 동기화).")]
    public float roarPeakDelay = 0.14f;
    [Tooltip("포효 직후 카메라 충격 흔들림 지속시간(초).")]
    public float roarShakeDuration = 1.15f;
    public float roarShakeAmplitude = 0.024f;
    [Tooltip("포효 중 복도 조명 깜빡임 지속시간(초).")]
    public float lightStrobeDuration = 2.05f;

    [Header("오디오 / 심박")]
    public string eatIdleSound = "en1_idle";
    public string doorLockedSound = "door_locked";
    public string monsterHearSound = "en1_hear";
    public string spotRoarSound = "en1_spot";
    public string walkStepSound = "plr_step_walk";
    public float discoveryHeartAdd = 8f;
    public float lockedDoorHeartAdd = 8f;
    public float spotHeartAdd = 35f;

    static readonly int HashIsEating = Animator.StringToHash("IsEating");
    static readonly int HashEatAlert = Animator.StringToHash("EatAlert");

    bool played;
    bool introPrepared;
    bool unlockDoorWhenChaseEnds;
    float baseSpotIntensity;
    float baseDoorLightIntensity;
    float strobeUntil = -1f;

    MonsterMovementAnimator movementAnim;
    MonsterDoorOpener doorOpener;
    MonsterVoice monsterVoice;
    NavMeshAgent monsterAgent;
    Animator monsterAnimator;

    Transform jawBone;
    Renderer woundRenderer;
    bool eatingGoreActive;
    GameObject eatingGoreRoot;
    GameObject jawMeatChunk;
    readonly Transform[] tearStrands = new Transform[3];
    readonly Vector3[] strandLocalOffsets =
    {
        new Vector3(0.00f, 0.03f, 0.00f),
        new Vector3(-0.04f, 0.02f, 0.05f),
        new Vector3(0.04f, 0.02f, -0.04f),
    };
    ParticleSystem tearBloodPS;
    Mesh cachedDropMesh;
    float biteEmitTimer;

    Camera activePlayerCam;
    AudioListener activePlayerListener;
    AudioListener cutsceneListener;
    Vector3 cachedBaseCamLocal;
    bool hasCachedBaseCamLocal;
    bool hudHidden;
    readonly List<Canvas> hiddenCanvases = new List<Canvas>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        IsPlaying = false;
        IsThreatMusicActive = false;
    }

    void Awake()
    {
        IsPlaying = false;
        IsThreatMusicActive = false;
        ResolveReferences();
        if (cutsceneCamera != null)
        {
            cutsceneCamera.enabled = false;
            cutsceneListener = cutsceneCamera.GetComponent<AudioListener>();
            if (cutsceneListener != null) cutsceneListener.enabled = false;
        }
        if (corridorSpotLight != null) baseSpotIntensity = corridorSpotLight.intensity;
        EnsureDoorCorridorLight();
        PrepareMonsterEatingState();
    }

    void Start()
    {
        if (introPrepared && monsterAnimator != null)
        {
            monsterAnimator.SetBool(HashIsEating, true);
            monsterAnimator.Play("Eat", 0, 0f);
            SetupEatingGoreFX();
        }
    }

    void OnEnable()
    {
        DoorPair.AnyMoved += HandleDoorMoved;
        if (monster != null) monster.OnChaseEnded += HandleMonsterChaseEnded;
    }

    void OnDisable()
    {
        DoorPair.AnyMoved -= HandleDoorMoved;
        if (monster != null) monster.OnChaseEnded -= HandleMonsterChaseEnded;
        CleanupEatingGoreFX();
        RestorePlayerViewAndHud();
        IsPlaying = false;
        IsThreatMusicActive = false;
    }

    void LateUpdate()
    {
        UpdateEatingGoreFX();
    }

    void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        HandleDebugOpenDoorShortcut();
#endif
        CheckOpenDoorThresholdTrigger();

        if (unlockDoorWhenChaseEnds && !IsPlaying && (monster == null || !monster.IsChasing))
            UnlockTutorialDoorAfterChase();

        UpdateCorridorLights();
    }

    void EnsureDoorCorridorLight()
    {
        if (doorCorridorLight == null && createDoorCorridorLight && tutorialDoor != null)
        {
            Vector3 doorCenter = tutorialDoor.GetDoorCenter();
            Vector3 toCorridor = EatWorldPos - doorCenter;
            toCorridor.y = 0f;
            Vector3 outDir = toCorridor.sqrMagnitude > 0.01f
                ? (Mathf.Abs(toCorridor.x) >= Mathf.Abs(toCorridor.z)
                    ? new Vector3(Mathf.Sign(toCorridor.x), 0f, 0f)
                    : new Vector3(0f, 0f, Mathf.Sign(toCorridor.z)))
                : Vector3.right;

            var go = new GameObject("TutorialDoorCorridorLight");
            go.transform.SetParent(transform, false);
            go.transform.position = doorCenter + outDir * 1.45f + Vector3.up * 2.30f;

            doorCorridorLight = go.AddComponent<Light>();
            doorCorridorLight.type = LightType.Point;
            doorCorridorLight.color = new Color(0.72f, 1.00f, 0.93f, 1f);
            doorCorridorLight.intensity = doorCorridorLightIntensity;
            doorCorridorLight.range = doorCorridorLightRange;
            doorCorridorLight.shadows = LightShadows.None;
        }

        if (doorCorridorLight != null)
            baseDoorLightIntensity = doorCorridorLight.intensity;
    }

    void UpdateCorridorLights()
    {
        bool strobing = Time.time < strobeUntil;
        if (corridorSpotLight != null && baseSpotIntensity > 0f)
        {
            corridorSpotLight.intensity = baseSpotIntensity * EvaluateFlickerMultiplier(strobing, 4.1f, 1.3f, 1.80f);
        }
        if (doorCorridorLight != null && baseDoorLightIntensity > 0f)
        {
            doorCorridorLight.intensity = baseDoorLightIntensity * EvaluateFlickerMultiplier(strobing, 9.7f, 6.2f, 1.45f);
        }
    }

    static float EvaluateFlickerMultiplier(bool strobing, float strobeSeed, float idleSeed, float strobePeak)
    {
        if (strobing)
        {
            float flash = Mathf.PerlinNoise(Time.time * 40f, strobeSeed);
            return flash > 0.58f ? strobePeak : (flash < 0.28f ? 0.58f : 0.92f);
        }
        float n = Mathf.PerlinNoise(Time.time * 7.5f, idleSeed);
        float dip = n > 0.82f ? 0.65f : 1f;
        return (0.90f + 0.14f * n) * dip;
    }

    void ResolveReferences()
    {
        if (tutorialDoor == null)
        {
            foreach (var b in FindObjectsByType<Beacon>(FindObjectsSortMode.None))
            {
                if (b.isTutorial && b.unlockDoor != null)
                {
                    tutorialDoor = b.unlockDoor;
                    break;
                }
            }
        }

        if (monster == null)
            monster = FindFirstObjectByType<MonsterChase>();

        if (monster != null)
        {
            movementAnim = monster.GetComponent<MonsterMovementAnimator>();
            doorOpener = monster.GetComponent<MonsterDoorOpener>();
            monsterVoice = monster.GetComponent<MonsterVoice>();
            monsterAgent = monster.GetComponent<NavMeshAgent>();
            monsterAnimator = monster.GetComponentInChildren<Animator>();
        }

        if (cutsceneCamera == null)
        {
            var camGo = GameObject.Find("IntroCutsceneCamera");
            if (camGo != null) cutsceneCamera = camGo.GetComponent<Camera>();
        }
    }

    Vector3 EatWorldPos => monsterEatPoint != null ? monsterEatPoint.position : defaultEatPosition;
    Quaternion EatWorldRot => monsterEatPoint != null ? monsterEatPoint.rotation : Quaternion.Euler(0f, defaultEatYaw, 0f);

    void PrepareMonsterEatingState()
    {
        if (monster == null) return;

        Vector3 eatPos = EatWorldPos;
        if (NavMesh.SamplePosition(eatPos, out NavMeshHit navHit, 2f, NavMesh.AllAreas))
            eatPos = navHit.position;
        Quaternion eatRot = EatWorldRot;

        monster.enabled = false;
        if (movementAnim != null) movementAnim.enabled = false;
        if (doorOpener != null) doorOpener.enabled = false;
        if (monsterVoice != null) monsterVoice.enabled = false;
        if (monsterAgent != null) monsterAgent.enabled = false;

        monster.transform.SetPositionAndRotation(eatPos, eatRot);

        if (corpseObject != null)
        {
            Vector3 cPos = eatPos + eatRot * corpseLocalOffset;
            cPos.y = eatPos.y - 0.01f;
            Quaternion cRot = eatRot * Quaternion.Euler(0f, corpseLocalYaw, 0f);
            corpseObject.transform.SetPositionAndRotation(cPos, cRot);
            corpseObject.SetActive(true);
        }

        if (monsterAnimator != null)
        {
            monsterAnimator.speed = 1f;
            monsterAnimator.SetBool(HashIsEating, true);
        }

        introPrepared = true;
    }

    void HandleDoorMoved(DoorPair door, bool opening, bool byPlayer)
    {
        if (played || IsPlaying || !opening || !byPlayer) return;
        if (tutorialDoor == null || door != tutorialDoor || door.IsLocked) return;
        if (GameProgress.IsEnded || PlayerCaughtSequence.IsRunning) return;

        played = true;
        StartCoroutine(RunSequence());
    }

    IEnumerator RunSequence()
    {
        IsPlaying = true;

        var fpc = FindFirstObjectByType<FirstPersonController>();
        var pi = FindFirstObjectByType<PlayerInteraction>();
        var cc = fpc != null ? fpc.GetComponent<CharacterController>() : null;

        if (fpc == null || pi == null || tutorialDoor == null || monster == null)
        {
            ReleasePlayerControls(fpc, pi);
            StartMonsterChaseNow();
            yield break;
        }

        SkillCheckManager.CancelActive();
        BeaconPipeQte.CancelActive();
        fpc.SetControlsEnabled(false);
        pi.SetInteractionEnabled(false);

        var ignoredDoorColliders = SetDoorCollisionIgnored(cc, tutorialDoor, true);

        Vector3 doorCenter = tutorialDoor.GetDoorCenter();
        Vector3 startPos = fpc.transform.position;
        Vector3 outward = ComputeOutwardDir(startPos, doorCenter);

        Vector3 p0 = startPos;
        float alongStart = Vector3.Dot(startPos - doorCenter, outward);
        float entryAlong = Mathf.Max(alongStart + 0.05f, -0.45f);
        if (alongStart <= -0.45f) entryAlong = -0.45f;
        Vector3 entryLine = doorCenter + outward * entryAlong;
        entryLine.y = startPos.y;
        Vector3 entry = Vector3.Lerp(startPos, entryLine, 0.7f);
        entry.y = startPos.y;

        Vector3 p2 = doorCenter + outward * Mathf.Max(walkOutBeyondDoor, alongStart + 0.75f);
        p2.y = startPos.y;

        float startYaw = fpc.transform.eulerAngles.y;
        float startPitch = fpc.LookPitch;
        Camera playerCam = fpc.playerCamera != null ? fpc.playerCamera : Camera.main;
        Vector3 baseCamLocal = playerCam != null ? fpc.firstPersonPosition : Vector3.zero;
        cachedBaseCamLocal = baseCamLocal;
        hasCachedBaseCamLocal = playerCam != null;

        // 1) 문이 열리며 문 중앙 정렬 + 복도 쪽 1인칭 시선 유도
        if (!string.IsNullOrEmpty(eatIdleSound))
            AudioManager.PlayExclusive(eatIdleSound, monster.transform);

        Vector3 eatAim = GetEatingAimPoint();
        float t = 0f;
        while (t < doorAlignTime)
        {
            float dt = Time.deltaTime;
            t += dt;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, doorAlignTime)));

            MovePlayerTowards(fpc.transform, cc, Vector3.Lerp(p0, entry, k), dt);
            AimCameraToward(fpc, playerCam, eatAim, startYaw, startPitch, k * 0.45f);
            yield return null;
        }

        // 2) 문 밖으로 몇 발자국 자동 전진 (1인칭으로 복도 너머의 존재를 인식)
        float stepTimer = 0.08f;
        Vector3 phase2Start = fpc.transform.position;
        Vector3 doorWaypoint = Vector3.Dot(doorCenter - phase2Start, outward) > 0.15f
            ? new Vector3(doorCenter.x, startPos.y, doorCenter.z)
            : Vector3.Lerp(phase2Start, p2, 0.45f);
        float midYaw = fpc.transform.eulerAngles.y;
        float midPitch = fpc.LookPitch;
        t = 0f;
        while (t < autoWalkDuration)
        {
            float dt = Time.deltaTime;
            t += dt;
            float u = Mathf.Clamp01(t / Mathf.Max(0.01f, autoWalkDuration));
            float k = Mathf.SmoothStep(0f, 1f, u);

            MovePlayerTowards(fpc.transform, cc, QuadBezier(phase2Start, doorWaypoint, p2, k), dt);

            stepTimer += dt;
            if (stepTimer >= footstepInterval)
            {
                stepTimer -= footstepInterval;
                if (!string.IsNullOrEmpty(walkStepSound))
                    AudioManager.Play(walkStepSound, fpc.transform);
            }
            if (playerCam != null)
            {
                float bob = Mathf.Sin(u * Mathf.PI * 4f) * walkBobAmplitude * (1f - u * 0.3f);
                playerCam.transform.localPosition = baseCamLocal + new Vector3(0f, bob, 0f);
            }

            eatAim = GetEatingAimPoint();
            AimCameraToward(fpc, playerCam, eatAim, midYaw, midPitch, Mathf.Clamp01(u * 1.15f));
            yield return null;
        }

        ResetPlayerCamOffset(playerCam, baseCamLocal);
        RestoreDoorCollision(cc, ignoredDoorColliders);

        // 플레이어 시선도 미리 몬스터 정면으로 정렬해 복귀 시 방향감 유지
        eatAim = GetEatingAimPoint();
        AimCameraToward(fpc, playerCam, eatAim, fpc.transform.eulerAngles.y, fpc.LookPitch, 1f);

        // 3) 전용 근접 컷신 카메라로 전환해 시체를 먹는 장면에 초점 (감상 중 뒤쪽 문이 닫히고 잠김)
        HideHud();
        SetCutsceneCameraActive(true, playerCam);
        if (HeartRateController.Instance != null && discoveryHeartAdd > 0f)
            HeartRateController.Instance.AddHeartRate(discoveryHeartAdd);

        ComputeCutsceneCameraPose(out Vector3 cutBasePos, out Vector3 cutPushPos, out Vector3 cutAimEat);
        float baseFov = cutsceneFov > 10f ? cutsceneFov : 48f;
        if (cutsceneCamera != null)
            cutsceneCamera.fieldOfView = baseFov;

        float doorCloseWait = Mathf.Max(0.05f, tutorialDoor.openSeconds);
        float closeAt = Mathf.Clamp(doorCloseDelayInCloseup, 0f, Mathf.Max(0f, eatCloseupDuration - doorCloseWait));
        bool doorClosed = false;

        t = 0f;
        while (t < eatCloseupDuration)
        {
            if (GameProgress.IsEnded) break;
            t += Time.deltaTime;
            if (!doorClosed && t >= closeAt)
            {
                doorClosed = true;
                CloseAndLockTutorialDoor();
            }
            if (!string.IsNullOrEmpty(eatIdleSound) && !AudioManager.IsExclusivePlaying(monster.transform))
                AudioManager.PlayExclusive(eatIdleSound, monster.transform);
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, eatCloseupDuration)));
            if (cutsceneCamera != null)
            {
                Vector3 pos = Vector3.Lerp(cutBasePos, cutPushPos, k);
                Vector3 aim = Vector3.Lerp(cutAimEat, monster.transform.position + Vector3.up * 0.92f, k * 0.45f);
                cutsceneCamera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(aim - pos, Vector3.up));
            }
            yield return null;
        }
        if (!doorClosed)
            CloseAndLockTutorialDoor();

        // 4) [추가] 1인칭 시점으로 돌아와 다시 방으로 들어가려 뒤돌아 닫힌 문을 열려 시도 → Monster_1이 그 소리를 듣고 반응
        SetCutsceneCameraActive(false, playerCam);
        ResetPlayerCamOffset(playerCam, baseCamLocal);

        if (postCloseupFirstPersonHold > 0f && !GameProgress.IsEnded)
            yield return new WaitForSeconds(postCloseupFirstPersonHold);

        if (!GameProgress.IsEnded)
            yield return StartCoroutine(RunReturnToClosedDoorPhase(fpc, cc, playerCam, baseCamLocal, doorCenter, outward, startPos.y));

        bool hearTriggered = false;
        if (!GameProgress.IsEnded)
            yield return StartCoroutine(RunTryLockedDoorPhase(playerCam, baseCamLocal, doorCenter, () => hearTriggered = true));

        if (!GameProgress.IsEnded)
            yield return StartCoroutine(RunTurnBackToMonsterPhase(fpc, playerCam));

        // 5) [기존 유지] 근접 컷신 카메라로 다시 전환: Monster_1이 고개를 들고 플레이어를 노려봄 (EatToAlert)
        SnapEatingGoreOnAlert();
        if (!hearTriggered && !string.IsNullOrEmpty(eatIdleSound))
            AudioManager.StopExclusive(monster.transform, 0.08f);

        Vector3 alertCamStart = cutPushPos;
        Vector3 headAimStart = monster.transform.position + Vector3.up * 0.95f;
        if (cutsceneCamera != null)
        {
            cutsceneCamera.fieldOfView = baseFov;
            cutsceneCamera.transform.SetPositionAndRotation(alertCamStart, Quaternion.LookRotation(headAimStart - alertCamStart, Vector3.up));
        }
        SetCutsceneCameraActive(true, playerCam);

        if (monsterAnimator != null)
        {
            monsterAnimator.speed = 0.72f / Mathf.Max(0.25f, eatAlertDuration);
            monsterAnimator.SetBool(HashIsEating, false);
            monsterAnimator.ResetTrigger(HashEatAlert);
            monsterAnimator.SetTrigger(HashEatAlert);
        }

        Quaternion mStartRot = monster.transform.rotation;
        Vector3 toPlayer = fpc.transform.position - monster.transform.position;
        toPlayer.y = 0f;
        Quaternion mEndRot = toPlayer.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(toPlayer.normalized, Vector3.up)
            : mStartRot;

        Vector3 mFwd = monster.transform.position + mEndRot * Vector3.forward * 1.15f + Vector3.up * 1.28f;
        Vector3 mWorldFwd = (mEndRot * Vector3.forward);
        Vector3 southSide = Vector3.Cross(Vector3.up, mWorldFwd).normalized;
        if (Vector3.Dot(southSide, Vector3.forward) > 0f) southSide = -southSide;
        Vector3 alertCamEnd = monster.transform.position + mWorldFwd * 2.40f + southSide * 1.05f + Vector3.up * 1.16f;

        t = 0f;
        while (t < eatAlertDuration)
        {
            if (GameProgress.IsEnded) break;
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / Mathf.Max(0.01f, eatAlertDuration));
            float rotK = Mathf.SmoothStep(0f, 1f, u);
            monster.transform.rotation = Quaternion.Slerp(mStartRot, mEndRot, rotK);
            monster.SetAlertColorFactor(Mathf.Clamp01(u * 0.75f));

            if (cutsceneCamera != null)
            {
                Vector3 camPos = Vector3.Lerp(alertCamStart, alertCamEnd, rotK);
                Vector3 aim = Vector3.Lerp(headAimStart, mFwd, rotK);
                cutsceneCamera.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(aim - camPos, Vector3.up));
            }
            yield return null;
        }

        monster.transform.rotation = mEndRot;

        // 6) [기존 유지] 포효(Monster_Roar)! — 4족 자세를 유지한 채 머리·입을 크게 벌리고 울부짖는 클로즈업 감상 → 추격 약 0.5초 전 1인칭 복귀
        if (monsterAnimator != null)
            monsterAnimator.speed = 1.50f / Mathf.Max(0.6f, roarTotalDuration);

        float lead = Mathf.Clamp(roarReturnLeadTime, 0.25f, roarTotalDuration - 0.35f);
        float roarCloseupTime = roarTotalDuration - lead;

        bool roarTriggered = false;
        float shakeElapsed = -1f;
        Vector3 roarCamBase = alertCamEnd;
        Vector3 roarDir = (GetMonsterHeadPoint() - roarCamBase).normalized;
        t = 0f;
        while (t < roarCloseupTime)
        {
            if (GameProgress.IsEnded) break;
            float dt = Time.deltaTime;
            t += dt;
            float u = Mathf.Clamp01(t / Mathf.Max(0.01f, roarCloseupTime));

            if (!roarTriggered && t >= roarPeakDelay)
            {
                roarTriggered = true;
                shakeElapsed = 0f;
                TriggerRoarAudioAndThreatCues();
            }

            monster.SetAlertColorFactor(roarTriggered ? 1f : Mathf.Lerp(0.75f, 1f, u));

            if (cutsceneCamera != null)
            {
                // 입을 크게 벌리며 포효하는 머리에 초점을 맞춰 살짝 줌인 + 억제된 진동으로 입 벌린 실루엣 강조
                float zoomK = Mathf.Sin(Mathf.Clamp01(u / 0.65f) * Mathf.PI * 0.5f);
                Vector3 baseAim = GetMonsterHeadPoint() + Vector3.up * (0.08f * zoomK);
                Vector3 shakeOffset = Vector3.zero;
                if (shakeElapsed >= 0f)
                {
                    shakeElapsed += dt;
                    if (shakeElapsed < roarShakeDuration)
                    {
                        float fade = Mathf.Clamp01(1f - shakeElapsed / Mathf.Max(0.01f, roarShakeDuration));
                        float amp = roarShakeAmplitude * fade;
                        shakeOffset = new Vector3(
                            (Mathf.PerlinNoise(Time.time * 54f, 0.3f) - 0.5f) * 2f * amp,
                            (Mathf.PerlinNoise(0.9f, Time.time * 58f) - 0.5f) * 2f * amp,
                            0f);
                    }
                }
                cutsceneCamera.fieldOfView = Mathf.Clamp(Mathf.Lerp(baseFov, baseFov + roarFovPunch, zoomK), 32f, 75f);
                Vector3 camPos = roarCamBase + roarDir * (0.36f * zoomK) + shakeOffset;
                cutsceneCamera.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(baseAim - camPos, Vector3.up));
            }
            yield return null;
        }

        if (!roarTriggered)
        {
            roarTriggered = true;
            TriggerRoarAudioAndThreatCues();
        }
        monster.SetAlertColorFactor(1f);

        // 7) [기존 유지] 추격 시작 약 0.5초 전: 플레이어 1인칭 시점으로 전환 + HUD 복귀 + 조작 즉시 해제!
        RestorePlayerViewAndHud();
        AimCameraToward(fpc, playerCam, monster.transform.position + Vector3.up * 1.15f, fpc.transform.eulerAngles.y, fpc.LookPitch, 1f);
        ResetPlayerCamOffset(playerCam, baseCamLocal);
        ReleasePlayerControls(fpc, pi);

        float remain = lead;
        t = 0f;
        while (t < remain)
        {
            if (GameProgress.IsEnded) break;
            float dt = Time.deltaTime;
            t += dt;
            if (playerCam != null && !PlayerCaughtSequence.IsRunning && !PlayerHide.IsPlayerHiding && shakeElapsed >= 0f && shakeElapsed < roarShakeDuration)
            {
                shakeElapsed += dt;
                float fade = Mathf.Clamp01(1f - shakeElapsed / Mathf.Max(0.01f, roarShakeDuration));
                float amp = roarShakeAmplitude * 0.55f * fade;
                playerCam.transform.localPosition = baseCamLocal + new Vector3(
                    (Mathf.PerlinNoise(Time.time * 52f, 0.2f) - 0.5f) * 2f * amp,
                    (Mathf.PerlinNoise(0.7f, Time.time * 55f) - 0.5f) * 2f * amp,
                    0f);
            }
            yield return null;
        }

        if (playerCam != null && !PlayerCaughtSequence.IsRunning)
            ResetPlayerCamOffset(playerCam, baseCamLocal);

        // 8) 실제 추격 질주 시작!
        StartMonsterChaseNow();
    }

    IEnumerator RunReturnToClosedDoorPhase(FirstPersonController fpc, CharacterController cc, Camera playerCam, Vector3 baseCamLocal, Vector3 doorCenter, Vector3 outward, float groundY)
    {
        Vector3 retStartPos = fpc.transform.position;
        Vector3 doorStandPos = doorCenter + outward * Mathf.Max(0.65f, doorTryDistance);
        doorStandPos.y = groundY;
        Vector3 doorAim = doorCenter + Vector3.up * 1.26f;

        float retStartYaw = fpc.transform.eulerAngles.y;
        float retStartPitch = fpc.LookPitch;
        float stepInterval = Mathf.Max(0.18f, footstepInterval * 0.78f);
        float stepTimer = stepInterval * 0.5f;

        float dur = Mathf.Max(0.05f, returnToDoorDuration);
        float t = 0f;
        while (t < dur)
        {
            if (GameProgress.IsEnded) break;
            float dt = Time.deltaTime;
            t += dt;
            float u = Mathf.Clamp01(t / dur);
            float moveK = Mathf.SmoothStep(0f, 1f, u);
            float rotK = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / 0.75f));

            MovePlayerTowards(fpc.transform, cc, Vector3.Lerp(retStartPos, doorStandPos, moveK), dt);

            stepTimer += dt;
            if (stepTimer >= stepInterval)
            {
                stepTimer -= stepInterval;
                if (!string.IsNullOrEmpty(walkStepSound))
                    AudioManager.Play(walkStepSound, fpc.transform);
            }

            if (playerCam != null)
            {
                float bob = Mathf.Sin(u * Mathf.PI * 3f) * (walkBobAmplitude * 0.85f) * (1f - u * 0.25f);
                playerCam.transform.localPosition = baseCamLocal + new Vector3(0f, bob, 0f);
            }

            AimCameraToward(fpc, playerCam, doorAim, retStartYaw, retStartPitch, rotK);
            yield return null;
        }

        AimCameraToward(fpc, playerCam, doorAim, fpc.transform.eulerAngles.y, fpc.LookPitch, 1f);
        ResetPlayerCamOffset(playerCam, baseCamLocal);
    }

    IEnumerator RunTryLockedDoorPhase(Camera playerCam, Vector3 baseCamLocal, Vector3 doorCenter, System.Action onMonsterHeard)
    {
        float dur = Mathf.Max(0.3f, tryOpenDoorDuration);
        float t1 = Mathf.Clamp(firstRattleTime, 0.02f, dur - 0.25f);
        float t2 = Mathf.Clamp(secondRattleTime, t1 + 0.18f, dur - 0.12f);
        float hearAt = Mathf.Clamp(t2 + Mathf.Max(0.04f, hearReactionDelayAfterSecondRattle), t2 + 0.04f, dur);

        bool rattle1 = false;
        bool rattle2 = false;
        bool heard = false;
        float rattleElapsed = -1f;
        float rattleStrength = 1f;
        float rattleSign = 1f;
        const float rattleDuration = 0.24f;

        float t = 0f;
        while (t < dur)
        {
            if (GameProgress.IsEnded) break;
            float dt = Time.deltaTime;
            t += dt;

            if (!rattle1 && t >= t1)
            {
                rattle1 = true;
                rattleElapsed = 0f;
                rattleStrength = 1f;
                rattleSign = 1f;
                if (!string.IsNullOrEmpty(doorLockedSound))
                    AudioManager.Play(doorLockedSound, doorCenter);
                if (HeartRateController.Instance != null && lockedDoorHeartAdd > 0f)
                    HeartRateController.Instance.AddHeartRate(lockedDoorHeartAdd);
            }

            if (!rattle2 && t >= t2)
            {
                rattle2 = true;
                rattleElapsed = 0f;
                rattleStrength = 1.25f;
                rattleSign = -1f;
                if (!string.IsNullOrEmpty(doorLockedSound))
                    AudioManager.Play(doorLockedSound, doorCenter);
            }

            if (!heard && t >= hearAt)
            {
                heard = true;
                if (!string.IsNullOrEmpty(monsterHearSound))
                    AudioManager.PlayExclusive(monsterHearSound, monster.transform);
                onMonsterHeard?.Invoke();
            }

            if (playerCam != null)
            {
                if (rattleElapsed >= 0f && rattleElapsed < rattleDuration)
                {
                    rattleElapsed += dt;
                    float p = Mathf.Clamp01(rattleElapsed / rattleDuration);
                    float env = Mathf.Sin(p * Mathf.PI) * (1f - p * 0.35f) * rattleStrength;
                    float jx = (Mathf.PerlinNoise(Time.time * 48f, 1.1f) - 0.5f) * 2f * doorTryShakeAmplitude * env;
                    float jy = (Mathf.PerlinNoise(2.3f, Time.time * 52f) - 0.5f) * 2f * doorTryShakeAmplitude * 0.7f * env;
                    float jz = Mathf.Sin(p * Mathf.PI * 2f) * doorTryShakeAmplitude * 0.9f * env;
                    playerCam.transform.localPosition = baseCamLocal + new Vector3(jx, jy, jz);
                    float roll = rattleSign * Mathf.Sin(p * Mathf.PI * 3f) * doorTryShakeRoll * env;
                    float pitchJit = -Mathf.Sin(p * Mathf.PI * 2f) * (doorTryShakeRoll * 0.6f) * env;
                    playerCam.transform.localRotation = Quaternion.Euler(pitchJit, 0f, roll);
                }
                else
                {
                    ResetPlayerCamOffset(playerCam, baseCamLocal);
                }
            }

            yield return null;
        }

        if (!heard && !GameProgress.IsEnded)
        {
            if (!string.IsNullOrEmpty(monsterHearSound))
                AudioManager.PlayExclusive(monsterHearSound, monster.transform);
            onMonsterHeard?.Invoke();
        }
        ResetPlayerCamOffset(playerCam, baseCamLocal);
    }

    IEnumerator RunTurnBackToMonsterPhase(FirstPersonController fpc, Camera playerCam)
    {
        float startYaw = fpc.transform.eulerAngles.y;
        float startPitch = fpc.LookPitch;
        float dur = Mathf.Max(0.05f, turnBackToMonsterDuration);
        float t = 0f;
        while (t < dur)
        {
            if (GameProgress.IsEnded) break;
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
            AimCameraToward(fpc, playerCam, GetEatingAimPoint(), startYaw, startPitch, k);
            yield return null;
        }

        AimCameraToward(fpc, playerCam, GetEatingAimPoint(), fpc.transform.eulerAngles.y, fpc.LookPitch, 1f);

        if (monsterGlanceHold > 0f && !GameProgress.IsEnded)
            yield return new WaitForSeconds(monsterGlanceHold);
    }

    void CloseAndLockTutorialDoor()
    {
        if (tutorialDoor == null) return;
        if (tutorialDoor.IsOpen) tutorialDoor.Close();
        if (!tutorialDoor.IsLocked) tutorialDoor.Lock();
    }

    static void ResetPlayerCamOffset(Camera playerCam, Vector3 baseCamLocal)
    {
        if (playerCam == null) return;
        playerCam.transform.localPosition = baseCamLocal;
        playerCam.transform.localRotation = Quaternion.identity;
    }

    void TriggerRoarAudioAndThreatCues()
    {
        IsThreatMusicActive = true;
        strobeUntil = Time.time + lightStrobeDuration;

        if (!string.IsNullOrEmpty(spotRoarSound))
            AudioManager.PlayExclusive(spotRoarSound, monster.transform);
        if (monsterVoice != null)
            monsterVoice.MarkSpotPlayed();
        if (HeartRateController.Instance != null && spotHeartAdd > 0f)
            HeartRateController.Instance.AddHeartRate(spotHeartAdd);
    }

    void ComputeCutsceneCameraPose(out Vector3 startPos, out Vector3 pushPos, out Vector3 lookPoint)
    {
        Vector3 mPos = monster.transform.position;
        Vector3 cPos = corpseObject != null ? corpseObject.transform.position : mPos + monster.transform.forward * 0.9f;
        lookPoint = Vector3.Lerp(cPos + Vector3.up * 0.28f, mPos + Vector3.up * 0.72f, 0.45f);

        if (!autoPlaceCamera && cutsceneCamera != null)
        {
            startPos = cutsceneCamera.transform.position;
        }
        else
        {
            // 복도 진행 축(문→몬스터) 기준 대각선 전방 ~3.1m, 낮은 앵글
            Vector3 toMonster = (mPos - new Vector3(14.45f, mPos.y, 1.35f));
            toMonster.y = 0f;
            Vector3 fwd = toMonster.sqrMagnitude > 0.01f ? toMonster.normalized : Vector3.right;
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            startPos = Vector3.Lerp(cPos, mPos, 0.35f) - fwd * 2.95f + side * 0.55f + Vector3.up * 0.86f;
        }

        Vector3 pushDir = lookPoint - startPos;
        pushDir.y = 0f;
        pushDir = pushDir.sqrMagnitude > 0.001f ? pushDir.normalized : Vector3.right;
        pushPos = startPos + pushDir * closeupPushDistance + Vector3.up * 0.04f;
    }

    void SetCutsceneCameraActive(bool active, Camera playerCam)
    {
        if (cutsceneCamera == null) return;

        if (active)
        {
            activePlayerCam = playerCam;
            if (activePlayerCam != null)
            {
                activePlayerListener = activePlayerCam.GetComponent<AudioListener>();
                if (activePlayerListener != null && cutsceneListener != null)
                {
                    activePlayerListener.enabled = false;
                    cutsceneListener.enabled = true;
                }
                activePlayerCam.enabled = false;
            }
            cutsceneCamera.enabled = true;
        }
        else
        {
            if (cutsceneListener != null) cutsceneListener.enabled = false;
            cutsceneCamera.enabled = false;
            if (activePlayerListener != null) activePlayerListener.enabled = true;
            if (activePlayerCam != null) activePlayerCam.enabled = true;
        }
    }

    void RestorePlayerViewAndHud()
    {
        SetCutsceneCameraActive(false, activePlayerCam);
        if (activePlayerCam != null && hasCachedBaseCamLocal && !PlayerCaughtSequence.IsRunning)
            ResetPlayerCamOffset(activePlayerCam, cachedBaseCamLocal);
        activePlayerCam = null;
        activePlayerListener = null;
        hasCachedBaseCamLocal = false;
        ShowHud();
    }

    void HideHud()
    {
        if (hudHidden) return;
        hudHidden = true;
        hiddenCanvases.Clear();
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!c.isRootCanvas || !c.enabled) continue;
            if (c.renderMode == RenderMode.WorldSpace) continue;
            c.enabled = false;
            hiddenCanvases.Add(c);
        }
    }

    void ShowHud()
    {
        if (!hudHidden) return;
        hudHidden = false;
        foreach (var c in hiddenCanvases)
            if (c != null) c.enabled = true;
        hiddenCanvases.Clear();
    }

    void ReleasePlayerControls(FirstPersonController fpc, PlayerInteraction pi)
    {
        if (fpc != null) fpc.SetControlsEnabled(true);
        if (pi != null) pi.SetInteractionEnabled(true);
        IsPlaying = false;
    }

    void StartMonsterChaseNow()
    {
        CleanupEatingGoreFX();
        ActivateMonsterAI(forceImmediateChase: true);
        IsThreatMusicActive = false;
        if (tutorialDoor != null && tutorialDoor.IsLocked)
            unlockDoorWhenChaseEnds = (monster != null && monster.IsChasing);
        if (!unlockDoorWhenChaseEnds)
            UnlockTutorialDoorAfterChase();
    }

    void HandleMonsterChaseEnded(MonsterChase _)
    {
        if (unlockDoorWhenChaseEnds && !IsPlaying)
            UnlockTutorialDoorAfterChase();
    }

    void UnlockTutorialDoorAfterChase()
    {
        unlockDoorWhenChaseEnds = false;
        if (tutorialDoor != null && tutorialDoor.IsLocked)
            tutorialDoor.Unlock();
    }

    static Transform FindChildRecursive(Transform root, string targetName)
    {
        if (root == null) return null;
        if (root.name == targetName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var found = FindChildRecursive(root.GetChild(i), targetName);
            if (found != null) return found;
        }
        return null;
    }

    void SetupEatingGoreFX()
    {
        if (monster == null || corpseObject == null) return;
        CleanupEatingGoreFX();

        jawBone = FindChildRecursive(monster.transform, "Jaw")
               ?? FindChildRecursive(monster.transform, "Head")
               ?? monster.transform;
        var woundTr = FindChildRecursive(corpseObject.transform, "Corpse_Wound");
        woundRenderer = woundTr != null ? woundTr.GetComponent<Renderer>() : null;
        var bloodTr = FindChildRecursive(corpseObject.transform, "Corpse_BloodPool");
        var bloodRend = bloodTr != null ? bloodTr.GetComponent<Renderer>() : null;

        Material matFlesh = woundRenderer != null ? woundRenderer.sharedMaterial : null;
        Material matBlood = bloodRend != null ? bloodRend.sharedMaterial : matFlesh;
        if (matFlesh == null) return;

        eatingGoreRoot = new GameObject("EatingGoreFX");
        eatingGoreRoot.transform.SetParent(transform, false);

        // 입에 물린 찢어진 살덩어리 (Monster_Armature 본 100배 스케일 상속 방지를 위해 eatingGoreRoot 아래 1:1 스케일로 배치)
        jawMeatChunk = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        jawMeatChunk.name = "JawMeatChunk";
        var chunkCol = jawMeatChunk.GetComponent<Collider>();
        if (chunkCol != null) { chunkCol.enabled = false; Destroy(chunkCol); }
        jawMeatChunk.GetComponent<Renderer>().sharedMaterial = matFlesh;
        jawMeatChunk.transform.SetParent(eatingGoreRoot.transform, false);
        jawMeatChunk.transform.position = jawBone.position;
        jawMeatChunk.transform.localScale = new Vector3(0.055f, 0.085f, 0.048f);

        // 가슴 상처와 턱 사이를 잇는 탄성 근육/힘줄 가닥 3줄
        for (int i = 0; i < tearStrands.Length; i++)
        {
            var st = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            st.name = $"FleshTearStrand_{i}";
            var col = st.GetComponent<Collider>();
            if (col != null) { col.enabled = false; Destroy(col); }
            st.GetComponent<Renderer>().sharedMaterial = (i == 0) ? matFlesh : matBlood;
            st.transform.SetParent(eatingGoreRoot.transform, false);
            tearStrands[i] = st.transform;
        }

        // 턱에서 뚝뚝 떨어지는 3D 선혈 물방울 파티클 (1:1 월드 스케일 보장)
        var tmpSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        cachedDropMesh = tmpSphere.GetComponent<MeshFilter>().sharedMesh;
        DestroyImmediate(tmpSphere);

        var psGo = new GameObject("TearBloodDroplets", typeof(ParticleSystem));
        psGo.transform.SetParent(eatingGoreRoot.transform, false);
        psGo.transform.position = jawBone.position;
        psGo.transform.localScale = Vector3.one;
        tearBloodPS = psGo.GetComponent<ParticleSystem>();
        var main = tearBloodPS.main;
        main.loop = true;
        main.playOnAwake = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.52f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 1.15f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.010f, 0.024f);
        main.gravityModifier = 1.9f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 96;

        var emission = tearBloodPS.emission;
        emission.rateOverTime = 16f;

        var shape = tearBloodPS.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.045f;

        var psRend = psGo.GetComponent<ParticleSystemRenderer>();
        psRend.renderMode = ParticleSystemRenderMode.Mesh;
        psRend.mesh = cachedDropMesh;
        psRend.sharedMaterial = matBlood;
        psRend.velocityScale = 0.04f;

        eatingGoreActive = true;
    }

    void UpdateEatingGoreFX()
    {
        if (!eatingGoreActive || jawBone == null || corpseObject == null) return;

        Vector3 jawPos = jawBone.position;
        Vector3 woundCenter = woundRenderer != null
            ? woundRenderer.bounds.center
            : corpseObject.transform.position + Vector3.up * 0.14f;

        if (tearBloodPS != null)
            tearBloodPS.transform.position = jawPos;

        for (int i = 0; i < tearStrands.Length; i++)
        {
            Transform st = tearStrands[i];
            if (st == null) continue;

            Vector3 start = woundCenter + corpseObject.transform.rotation * strandLocalOffsets[i];
            Vector3 diff = jawPos - start;
            float dist = diff.magnitude;
            if (dist < 0.03f || dist > 1.05f)
            {
                st.gameObject.SetActive(false);
                continue;
            }
            st.gameObject.SetActive(true);
            float jitter = Mathf.Sin(Time.time * (38f + i * 11f)) * 0.008f;
            Vector3 mid = (start + jawPos) * 0.5f + Vector3.right * jitter;
            st.position = mid;
            st.up = diff.normalized;
            float thickness = Mathf.Lerp(0.016f, 0.006f, Mathf.Clamp01(dist / 0.85f));
            if (i == 0) thickness *= 1.4f;
            st.localScale = new Vector3(thickness, dist * 0.5f, thickness);
        }

        if (jawMeatChunk != null)
        {
            float pulse = 1f + 0.14f * Mathf.Sin(Time.time * 19f);
            jawMeatChunk.transform.SetPositionAndRotation(jawPos, jawBone.rotation);
            jawMeatChunk.transform.localScale = new Vector3(0.055f * pulse, 0.085f, 0.048f * pulse);
        }

        biteEmitTimer += Time.deltaTime;
        if (biteEmitTimer >= 0.48f)
        {
            biteEmitTimer = 0f;
            if (tearBloodPS != null) tearBloodPS.Emit(7);
        }
    }

    void SnapEatingGoreOnAlert()
    {
        eatingGoreActive = false;
        for (int i = 0; i < tearStrands.Length; i++)
            if (tearStrands[i] != null) tearStrands[i].gameObject.SetActive(false);
        if (jawMeatChunk != null) jawMeatChunk.SetActive(false);
        if (tearBloodPS != null)
        {
            tearBloodPS.Emit(18);
            var em = tearBloodPS.emission;
            em.rateOverTime = 0f;
        }
    }

    void CleanupEatingGoreFX()
    {
        eatingGoreActive = false;
        if (jawMeatChunk != null) Destroy(jawMeatChunk);
        jawMeatChunk = null;
        if (tearBloodPS != null) Destroy(tearBloodPS.gameObject);
        tearBloodPS = null;
        if (eatingGoreRoot != null) Destroy(eatingGoreRoot);
        eatingGoreRoot = null;
        for (int i = 0; i < tearStrands.Length; i++) tearStrands[i] = null;
    }

    void ActivateMonsterAI(bool forceImmediateChase)
    {
        if (monsterAnimator != null)
        {
            monsterAnimator.speed = 1f;
            monsterAnimator.SetBool(HashIsEating, false);
            if (!forceImmediateChase)
                monsterAnimator.CrossFadeInFixedTime("Idle", 0.25f, 0);
        }
        if (monster == null) return;

        if (monsterAgent != null)
        {
            Vector3 pos = monster.transform.position;
            if (NavMesh.SamplePosition(pos, out NavMeshHit navHit, 3f, NavMesh.AllAreas))
                pos = navHit.position;
            monsterAgent.enabled = true;
            monsterAgent.Warp(pos);
            if (monsterAgent.isOnNavMesh) monsterAgent.isStopped = false;
        }
        if (movementAnim != null) movementAnim.enabled = true;
        if (doorOpener != null) doorOpener.enabled = true;
        if (monsterVoice != null) monsterVoice.enabled = true;
        monster.enabled = true;
        if (forceImmediateChase)
            monster.BeginChaseFromIntro();
    }

    void CheckOpenDoorThresholdTrigger()
    {
        if (played || IsPlaying || tutorialDoor == null || tutorialDoor.IsLocked || !tutorialDoor.IsOpen) return;
        if (tutorialDoor.OpenProgress < 0.20f) return;
        if (GameProgress.IsEnded || PlayerCaughtSequence.IsRunning || GameMenuManager.MenuOpen) return;

        var fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null || !fpc.ControlsEnabled) return;

        Vector3 doorCenter = tutorialDoor.GetDoorCenter();
        Vector3 outward = ComputeOutwardDir(fpc.transform.position, doorCenter);
        Vector3 right = Vector3.Cross(Vector3.up, outward);

        Vector3 delta = fpc.transform.position - doorCenter;
        delta.y = 0f;
        float along = Vector3.Dot(delta, outward);
        float side = Vector3.Dot(delta, right);

        // 열린 문 앞으로 접근해 문턱을 넘으려 할 때 E로 연 것과 동일하게 인트로 시퀀스 발동
        if (along >= -1.25f && along <= 1.60f && Mathf.Abs(side) <= 1.15f)
        {
            played = true;
            StartCoroutine(RunSequence());
        }
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    void HandleDebugOpenDoorShortcut()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        bool alt = kb.leftAltKey.isPressed || kb.rightAltKey.isPressed;
        if (!alt || !kb.oKey.wasPressedThisFrame) return;
        if (IsPlaying || GameProgress.IsEnded || GameMenuManager.MenuOpen || PlayerCaughtSequence.IsRunning) return;
        if (ExitCutsceneController.IsPlaying || Monster2ReleaseSequence.IsPlaying) return;

        DebugOpenTutorialDoor();
    }

    /// <summary>[테스트 전용 — Editor / Development Build 전용] Alt+O: 비콘을 스킵하고 첫 방 문을 즉시 열어둔다 (다가가면 동일한 인트로 컷신 재생).</summary>
    public void DebugOpenTutorialDoor()
    {
        ResolveReferences();
        SkillCheckManager.CancelActive();
        BeaconPipeQte.CancelActive();

        string notifyMsg = "DOOR UNLOCKED";
        foreach (var b in FindObjectsByType<Beacon>(FindObjectsSortMode.None))
        {
            if (b != null && b.isTutorial)
            {
                b.DebugComplete();
                if (tutorialDoor == null) tutorialDoor = b.unlockDoor;
                if (!string.IsNullOrEmpty(b.unlockedMessage)) notifyMsg = b.unlockedMessage;
                break;
            }
        }

        if (tutorialDoor != null)
        {
            if (tutorialDoor.IsLocked) tutorialDoor.Unlock();
            tutorialDoor.Open();
        }

        // 몬스터는 식사 인트로 대기 상태를 유지해 문 쪽으로 걸어가면 비콘 완료 후 연 것과 100% 동일하게 컷신이 이어진다
        var pi = FindFirstObjectByType<PlayerInteraction>();
        if (pi != null) pi.Notify(notifyMsg, 1.5f);
        Debug.Log("[TutorialIntro] Alt+O debug: tutorial beacon completed & door opened; cutscene armed for doorway entry.");
    }
#endif

    Vector3 ComputeOutwardDir(Vector3 playerPos, Vector3 doorCenter)
    {
        Vector3 dir = doorCenter - playerPos;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f)
        {
            dir = EatWorldPos - doorCenter;
            dir.y = 0f;
        }
        if (dir.sqrMagnitude < 0.01f) dir = Vector3.right;
        Vector3 toEat = EatWorldPos - doorCenter;
        toEat.y = 0f;
        if (toEat.sqrMagnitude > 0.1f && Vector3.Dot(dir.normalized, toEat.normalized) > 0.25f)
        {
            return Mathf.Abs(toEat.x) >= Mathf.Abs(toEat.z)
                ? new Vector3(Mathf.Sign(toEat.x), 0f, 0f)
                : new Vector3(0f, 0f, Mathf.Sign(toEat.z));
        }
        return dir.normalized;
    }

    Vector3 GetMonsterHeadPoint()
    {
        if (monster == null) return EatWorldPos + Vector3.up * 1.24f;
        return monster.transform.position + monster.transform.forward * 1.15f + Vector3.up * 1.24f;
    }

    Vector3 GetEatingAimPoint()
    {
        if (corpseObject != null)
        {
            Vector3 c = corpseObject.transform.position + Vector3.up * 0.55f;
            if (monster != null)
                return Vector3.Lerp(c, monster.transform.position + Vector3.up * 0.80f, 0.45f);
            return c;
        }
        return monster != null ? monster.transform.position + Vector3.up * 0.80f : EatWorldPos + Vector3.up * 0.7f;
    }

    static void MovePlayerTowards(Transform playerTr, CharacterController cc, Vector3 targetPos, float dt)
    {
        Vector3 delta = targetPos - playerTr.position;
        delta.y = 0f;
        if (cc != null && cc.enabled)
            cc.Move(delta + Vector3.up * (-2f * dt));
        else
            playerTr.position = new Vector3(targetPos.x, playerTr.position.y, targetPos.z);
    }

    static void AimCameraToward(FirstPersonController fpc, Camera cam, Vector3 worldTarget, float fromYaw, float fromPitch, float blend)
    {
        Vector3 eyePos = fpc.cameraPivot != null
            ? fpc.cameraPivot.position
            : (cam != null ? cam.transform.position : fpc.transform.position + Vector3.up * 1.6f);
        Vector3 d = worldTarget - eyePos;
        Vector3 flat = new Vector3(d.x, 0f, d.z);
        if (flat.sqrMagnitude < 0.0001f) return;

        float targetYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        float targetPitch = Mathf.Clamp(-Mathf.Atan2(d.y, flat.magnitude) * Mathf.Rad2Deg, -65f, 65f);

        float yawDelta = Mathf.DeltaAngle(fromYaw, targetYaw);
        fpc.transform.rotation = Quaternion.Euler(0f, fromYaw + yawDelta * blend, 0f);
        fpc.SetLookPitch(Mathf.Lerp(fromPitch, targetPitch, blend));
    }

    static Vector3 QuadBezier(Vector3 a, Vector3 b, Vector3 c, float t)
    {
        float u = 1f - t;
        return u * u * a + 2f * u * t * b + t * t * c;
    }

    static List<Collider> SetDoorCollisionIgnored(CharacterController cc, DoorPair door, bool ignore)
    {
        var list = new List<Collider>();
        if (cc == null || door == null) return list;
        foreach (var leaf in new[] { door.leafL, door.leafR })
        {
            if (leaf == null) continue;
            foreach (var col in leaf.GetComponentsInChildren<Collider>(true))
            {
                if (col == null || !col.enabled) continue;
                Physics.IgnoreCollision(cc, col, ignore);
                list.Add(col);
            }
        }
        return list;
    }

    static void RestoreDoorCollision(CharacterController cc, List<Collider> cols)
    {
        if (cc == null || cols == null) return;
        foreach (var col in cols)
            if (col != null) Physics.IgnoreCollision(cc, col, false);
    }
}
