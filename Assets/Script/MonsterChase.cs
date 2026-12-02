using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public class MonsterChase : MonoBehaviour
{
    public Transform target;
    private NavMeshAgent agent;

    [Header("공격 설정")]
    public float attackRange = 1.5f;      
    public float attackStopDuration = 4f; 
    private float attackStopTimer = 0f;

    [Header("이동 속도 (HeartRate 미사용)")]
    public float patrolSpeed = 2.5f;
    public float chaseSpeed = 6.5f; // 걷기 5 / 달리기 9 사이

    [Header("심박수 연동 수색 이동")]
    [Tooltip("플레이어 심박수(BPM)가 이 값을 초과하면 해당 시점의 플레이어 위치로 수색 이동합니다.")]
    public float heartRateAlertThreshold = 120f;
    [Tooltip("심박수 감지로 수색 이동할 때의 이동 속도 (순찰 2.5 ~ 추격 6.5 사이).")]
    public float heartInvestigateSpeed = 4.5f;
    private bool isInvestigatingHeartRate = false;
    private Vector3 heartInvestigateTarget;
    private float heartRecheckCooldown = 0f;
    private bool heartPathRetryAttempted = false;
    /// <summary>심박수 감지로 마지막 포착 지점을 수색 이동 중인지 (읽기 전용 외부 상태).</summary>
    public bool IsInvestigatingHeartRate => isInvestigatingHeartRate;

    [Header("근접 감지 설정 (360도 전방향)")]
    [Tooltip("시야각에 상관없이(등 뒤나 옆) 이 반경 내에 플레이어가 들어오면 즉시 감지합니다.")]
    public float closeDetectRadius = 3.6f; // 이전 2.8
    private float detectionMultiplier = 1f;
    public float CurrentCloseRadius => closeDetectRadius * detectionMultiplier;

    [Header("심박수 연동 시야 범위 설정")]
    [Tooltip("안정 BPM(배율 1.0)에서의 전방 시야 거리. 실제 거리 = 이 값 x HeartRateController.DetectionMultiplier. (이전 8)")]
    public float baseViewRadius = 12f;
    public float maxViewMultiplier = 1.1f;   
    [HideInInspector] public float viewRadius = 8f;
    [Range(0, 360)]
    public float viewAngle = 90f;
    [Tooltip("끄면(기본) 사방향 360도 감지. 켜면 근접 반경 밖에서는 viewAngle 부채꼴 안에서만 감지(구 방식).")]
    public bool limitToFov = false;

    [Header("추적 유지 시간")]
    public float loseTargetTime = 5f;
    private float loseTimer = 0f;
    private bool _isChasing = false;
    /// <summary>플레이어를 실제로 감지해 추격 중인지 (읽기 전용 외부 상태).</summary>
    public bool IsChasing => _isChasing;
    /// <summary>추격 시작/종료 이벤트 (UI·연출 시스템이 구독. MonsterChase는 구독자를 모른다).</summary>
    public event System.Action<MonsterChase> OnChaseStarted;
    public event System.Action<MonsterChase> OnChaseEnded;
    /// <summary>플레이어를 공격(잡음)했을 때 (사운드용).</summary>
    public event System.Action<MonsterChase> OnAttack;
    private bool isChasing
    {
        get => _isChasing;
        set
        {
            if (_isChasing == value) return;
            _isChasing = value;
            if (value) OnChaseStarted?.Invoke(this); else OnChaseEnded?.Invoke(this);
        }
    }

    [Header("추격 시 몬스터 색상 변경")]
    public Color chaseColor = new Color(1f, 0.15f, 0.15f, 1f);
    public float colorChangeSpeed = 5f;
    private List<Material> monsterMaterials = new List<Material>();
    private List<Color> originalColors = new List<Color>();
    private bool materialsCached = false;

    [Header("스마트 광역 순찰 설정")]
    public float patrolRadius = 28f;      
    public float visitedRoomRadius = 12f; 
    public float rotationSpeed = 135f;    

    private List<Vector3> visitedHistory = new List<Vector3>();
    private const int MAX_HISTORY = 12;

    private bool isScanningRoom = false;
    private List<Quaternion> scanRotations = new List<Quaternion>();
    private int currentScanIndex = 0;
    private float scanHoldTimer = 0f;
    private float stuckTimer = 0f;

    // 일반 문(DoorPair)을 직접 열고 통과시키는 컴포넌트 (없으면 Start 에서 한 번만 추가)
    private MonsterDoorOpener doorOpener;
    private bool WaitingForDoor => doorOpener != null && doorOpener.IsWaitingForDoor;

    void Awake()
    {
        EnsureMaterialCache();
    }

    void EnsureMaterialCache()
    {
        if (materialsCached) return;
        materialsCached = true;
        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        foreach (Renderer r in renderers)
        {
            if (r is LineRenderer) continue; // (구버전 씬 호환)
            foreach (Material mat in r.materials)
            {
                monsterMaterials.Add(mat);
                if (mat.HasProperty("_BaseColor")) originalColors.Add(mat.GetColor("_BaseColor"));
                else if (mat.HasProperty("_Color")) originalColors.Add(mat.color);
                else originalColors.Add(Color.white);
            }
        }
    }

    // ───── 비콘 강제 어그로 / 은신 목격 추격 ─────
    private float forcedUntil;
    private HideSpot huntSpot;
    private bool huntOpening;      // 캐비넷 앞에 도착해 멈춘 상태
    private bool huntDoorsOpened;
    private float huntFaceTimer;
    private float huntOpenTimer;
    private float huntDeadline;

    public bool IsForcedAggro => Time.time < forcedUntil;

    /// <summary>seconds 동안 시야와 상관없이 플레이어의 현재 위치를 추적한다 (속도/공격 규칙은 그대로). 은신/포획/재배치 시 해제.</summary>
    public void ForceAggro(float seconds)
    {
        if (PlayerHide.IsPlayerHiding || PlayerCaughtSequence.IsRunning || GhostState.Active) return;
        forcedUntil = Time.time + seconds;
    }

    public void ClearForcedAggro() { forcedUntil = 0f; }

    /// <summary>플레이어를 완전히 놓친다 (유령 모드): 강제 어그로/캐비넷 추적/추격/심박 수색을 해제하고 순찰로 복귀.</summary>
    public void ForgetPlayer()
    {
        bool engaged = isChasing || isInvestigatingHeartRate || huntSpot != null || IsForcedAggro;
        forcedUntil = 0f;
        CancelHunt();
        if (!engaged) return;
        isChasing = false;
        isInvestigatingHeartRate = false;
        isScanningRoom = false;
        heartRecheckCooldown = 0f;
        loseTimer = 0f;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            if (attackStopTimer <= 0f) agent.isStopped = false;
            PickSmartPatrolPoint();
        }
    }

    bool HuntingCurrent => huntSpot != null && PlayerHide.IsPlayerHiding && PlayerHide.Instance != null && PlayerHide.Instance.CurrentSpot == huntSpot;

    /// <summary>은신 진입 시점의 목격 판정 (실제 Raycast 시야). 은신 상태와 무관하게 평소 감지 규칙(거리/LOS)을 그대로 쓴다.</summary>
    public bool SeesPlayerForHide()
    {
        if (!isActiveAndEnabled || agent == null || !agent.enabled || !agent.isOnNavMesh) return false;
        if (attackStopTimer > 0f || PlayerCaughtSequence.IsRunning || GhostState.Active) return false;
        return SeesPlayerIgnoringHide();
    }

    /// <summary>플레이어가 실제로 숨는 모습을 봤다: 그 캐비넷으로 가서 문을 열고 포획한다.</summary>
    public void BeginHideHunt(HideSpot spot)
    {
        if (spot == null || GhostState.Active) return;
        huntSpot = spot;
        huntOpening = false;
        huntDoorsOpened = false;
        huntFaceTimer = 0f;
        huntDeadline = Time.time + 25f;
        forcedUntil = 0f;
        isScanningRoom = false;
        isChasing = true;
        loseTimer = loseTargetTime;
    }

    private void CancelHunt() { huntSpot = null; huntOpening = false; huntDoorsOpened = false; huntFaceTimer = 0f; }

    private void TickHideHunt()
    {
        isChasing = true;
        loseTimer = loseTargetTime;
        isScanningRoom = false;

        if (Time.time > huntDeadline) { CancelHunt(); return; }   // 도달 불가: 일반 규칙(숨은 플레이어는 포기)

        if (huntOpening)
        {
            // 도착: 멈춰서 캐비넷을 똑바로 바라본 뒤 문을 연다 → 문이 다 열리면 짧게 대치(0.3초) → 포획
            agent.isStopped = true;
            agent.velocity = Vector3.zero;
            Vector3 look = huntSpot.transform.position - transform.position;
            look.y = 0f;
            float ang = 0f;
            if (look.sqrMagnitude > 0.01f)
            {
                Quaternion want = Quaternion.LookRotation(look);
                ang = Quaternion.Angle(transform.rotation, want);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, want, 360f * Time.deltaTime);
            }
            huntFaceTimer += Time.deltaTime;
            if (!huntDoorsOpened && (ang <= 8f || huntFaceTimer >= 0.8f))
            {
                huntDoorsOpened = true;
                huntOpenTimer = huntSpot.ForceOpenDoors() + 0.3f;
            }
            if (huntDoorsOpened)
            {
                huntOpenTimer -= Time.deltaTime;
                if (huntOpenTimer <= 0f)
                {
                    CancelHunt();
                    AttackPlayer();   // 캐비닛에서 부드럽게 끌어낸 뒤 기존 잡힘 연출
                }
            }
            return;
        }

        Vector3 front = huntSpot.MonsterFrontPoint;
        if (!WaitingForDoor) agent.isStopped = false;
        agent.SetDestination(front);
        Vector3 d = front - transform.position;
        d.y = 0f;
        bool arrived = d.magnitude <= 1.0f || (!agent.pathPending && agent.hasPath && agent.remainingDistance <= agent.stoppingDistance + 0.3f);
        if (arrived && d.magnitude <= 3.0f && huntSpot.IsFrontClearFor(transform, target))
        {
            huntOpening = true;
            huntFaceTimer = 0f;
            agent.isStopped = true;
            agent.velocity = Vector3.zero;
        }
    }

    void Start()
    {
        agent = GetComponent<NavMeshAgent>();
        doorOpener = GetComponent<MonsterDoorOpener>();
        if (doorOpener == null) doorOpener = gameObject.AddComponent<MonsterDoorOpener>();
        RemoveRangeVisuals();

        agent.angularSpeed = 360f;
        agent.acceleration = 16f;
        agent.autoBraking = true;

        // 빌드(Player)에서는 NavMeshSurface 데이터가 에이전트 생성보다 늦게 올라와 'Failed to create agent because there is no valid NavMesh' 가 나고
        // 에이전트가 NavMesh 밖에 남아(isOnNavMesh=false) 몬스터가 전혀 움직이지 않을 수 있다 (에디터에서는 발생하지 않음).
        // Start 시점에는 NavMesh 가 로드돼 있으므로 가까운 NavMesh 위로 Warp 해 에이전트를 다시 만든다 (Hound 는 이미 같은 처리).
        if (agent.enabled && !agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out NavMeshHit startHit, 20f, NavMesh.AllAreas))
            agent.Warp(startHit.position);
        Debug.Log($"[MonsterChase] {name} agent.isOnNavMesh={agent.isOnNavMesh} (Start)");

        if (target == null)
        {
            GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
            if (playerObj != null) target = playerObj.transform;
        }

        EnsureMaterialCache();

        viewRadius = baseViewRadius * detectionMultiplier;
        RecordVisitedPoint(transform.position);
        PickSmartPatrolPoint();
    }

    void Update()
    {
        // 잡힘 연출 중에는 몬스터 정지 (끝난 뒤 attackStopDuration 만큼 더 정지)
        if (PlayerCaughtSequence.IsRunning)
        {
            isChasing = false;
            isInvestigatingHeartRate = false;
            heartRecheckCooldown = 0f;
            loseTimer = 0f;
            forcedUntil = 0f;
            CancelHunt();
            attackStopTimer = attackStopDuration;
            if (doorOpener != null) doorOpener.ResetDoorState();
            if (agent != null && agent.enabled && agent.isOnNavMesh)
            {
                agent.speed = patrolSpeed;
                agent.isStopped = true;
                agent.velocity = Vector3.zero;
            }
            return;
        }

        // 0. 플레이어가 캐비넷에 숨은 경우 즉시 추격 해제 및 순찰 복귀
        if (PlayerHide.IsPlayerHiding && !HuntingCurrent)
        {
            forcedUntil = 0f;      // 정상 은신: 강제 어그로도 해제
            CancelHunt();
            if (isChasing)
            {
                isChasing = false;
                loseTimer = 0f;
                RecordVisitedPoint(transform.position);
                PickSmartPatrolPoint();
            }
        }
        else if (!PlayerHide.IsPlayerHiding && huntSpot != null)
        {
            // 도착 전에 플레이어가 나왔다: 일반 추격으로 전환
            CancelHunt();
            isChasing = true;
            loseTimer = loseTargetTime;
        }

        if (GhostState.Active) ForgetPlayer();   // 유령 모드(스텔스)는 강제 어그로보다 우선

        if (target == null || !agent.enabled || !agent.isOnNavMesh) return;

        // 1. 공격 후 4초 정지 처리
        if (attackStopTimer > 0f)
        {
            attackStopTimer -= Time.deltaTime;
            agent.isStopped = true;
            agent.velocity = Vector3.zero;

            UpdateStatsByHeartRate();
            UpdateMonsterColor();

            if (attackStopTimer <= 0f)
            {
                agent.isStopped = false;
                PickSmartPatrolPoint();
            }
            return;
        }

        // 1.5 숨는 모습을 본 캐비넷으로 이동 → 문 강제 개방 → 포획
        if (HuntingCurrent)
        {
            TickHideHunt();
            UpdateStatsByHeartRate();
            UpdateMonsterColor();
            return;
        }

        // 2. 플레이어 접촉 공격 판정
        float distToPlayer = HorizontalDistance(transform.position, target.position);

        if (distToPlayer <= attackRange && !PlayerHide.IsPlayerHiding && !GhostState.Active && HasClearContact())
        {
            AttackPlayer();
            return;
        }

        // 3. 시야 감지 판정
        if (IsPlayerInSight() || IsForcedAggro)
        {
            isChasing = true;
            isScanningRoom = false;
            isInvestigatingHeartRate = false;
            if (!WaitingForDoor) agent.isStopped = false;   // 문이 열리길 기다리는 중이면 정지 유지
            loseTimer = loseTargetTime;
        }
        else if (isChasing)
        {
            loseTimer -= Time.deltaTime;
            if (loseTimer <= 0f)
            {
                isChasing = false;
                RecordVisitedPoint(transform.position);
                PickSmartPatrolPoint();
            }
        }

        // 4. 상태별 이동
        if (isChasing)
        {
            agent.SetDestination(target.position);
        }
        else
        {
            if (heartRecheckCooldown > 0f)
                heartRecheckCooldown = Mathf.Max(0f, heartRecheckCooldown - Time.deltaTime);

            if (!isInvestigatingHeartRate)
                TryStartHeartRateInvestigation();

            if (isInvestigatingHeartRate)
                HeartRateInvestigateBehavior();
            else
                SmartPatrolBehavior();
        }

        UpdateStatsByHeartRate();
        UpdateMonsterColor();
    }

    /// <summary>인트로 포효 등 추격 직전 상태에서 몬스터 색상을 추격 붉은색으로 즉시/선형 보간합니다.</summary>
    public void SetAlertColorFactor(float blend01)
    {
        EnsureMaterialCache();
        float k = Mathf.Clamp01(blend01);
        for (int i = 0; i < monsterMaterials.Count; i++)
        {
            Material mat = monsterMaterials[i];
            if (mat == null) continue;
            Color targetColor = Color.Lerp(originalColors[i], chaseColor, k);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", targetColor);
            if (mat.HasProperty("_Color")) mat.color = targetColor;
        }
    }

    /// <summary>튜토리얼 인트로 연출 직후 즉시 추격 상태로 진입합니다.</summary>
    public void BeginChaseFromIntro()
    {
        EnsureMaterialCache();
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (target == null)
        {
            GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
            if (playerObj != null) target = playerObj.transform;
        }
        isScanningRoom = false;
        isInvestigatingHeartRate = false;
        heartRecheckCooldown = 0f;
        attackStopTimer = 0f;
        loseTimer = loseTargetTime;
        if (doorOpener != null) doorOpener.ResetDoorState();
        if (PlayerHide.IsPlayerHiding || GameProgress.IsEnded || PlayerCaughtSequence.IsRunning || GhostState.Active)
        {
            isChasing = false;
            return;
        }
        isChasing = true;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = false;
            if (target != null) agent.SetDestination(target.position);
        }
        UpdateStatsByHeartRate();
    }

    /// <summary>잡힘 연출 중 암전 상태에서 호출: 새 위치로 안전하게 재배치하고 추격/순찰 상태를 초기화.</summary>
    public void Relocate(Vector3 pos, Quaternion rot)
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        isChasing = false;
        isScanningRoom = false;
        isInvestigatingHeartRate = false;
        heartRecheckCooldown = 0f;
        loseTimer = 0f;
        forcedUntil = 0f;
        CancelHunt();
        stuckTimer = 0f;
        scanHoldTimer = 0f;
        if (doorOpener != null) doorOpener.ResetDoorState();
        attackStopTimer = attackStopDuration; // 부활 직후 잠시 정지 후 순찰 시작
        visitedHistory.Clear();
        if (agent != null && agent.enabled)
        {
            if (agent.isOnNavMesh) agent.ResetPath();
            if (NavMesh.SamplePosition(pos, out var navHit, 2f, NavMesh.AllAreas)) pos = navHit.position;
            agent.Warp(pos);
            transform.rotation = rot;
            if (agent.isOnNavMesh)
            {
                agent.velocity = Vector3.zero;
                agent.isStopped = true;
            }
            else Debug.LogWarning("[MonsterChase] Relocate: NavMesh 위가 아님 " + pos);
        }
        else transform.SetPositionAndRotation(pos, rot);
        RecordVisitedPoint(transform.position);
    }

    // 얇은 벽(0.2m) 너머에 붙어 있어도 수평 거리만으로 포획되던 문제 방지: 몬스터와 플레이어 사이에 벽/문 등 콜라이더가 있으면 접촉 포획 불가.
    // (Monster 2 의 CanReachAndAttackPlayer 와 같은 규칙)
    private bool HasClearContact()
    {
        Vector3 from = transform.position + Vector3.up * 1.0f;
        Vector3 to = target.position + Vector3.up * 1.0f;
        Vector3 d = to - from;
        float dist = d.magnitude;
        if (dist < 0.05f) return true;
        var hits = Physics.RaycastAll(from, d / dist, dist, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Transform t = hits[i].collider.transform;
            if (t.IsChildOf(transform) || t.IsChildOf(target) || target.IsChildOf(t)) continue;
            return false;
        }
        return true;
    }

    private void AttackPlayer()
    {
        forcedUntil = 0f;
        CancelHunt();
        isChasing = false;
        isScanningRoom = false;
        isInvestigatingHeartRate = false;
        heartRecheckCooldown = 0f;
        loseTimer = 0f;
        if (doorOpener != null) doorOpener.ResetDoorState();

        // 잡힘 연출/피해 처리는 PlayerCaughtSequence가 전담 (한 번만 실행)
        bool wasRunning = PlayerCaughtSequence.IsRunning;
        if (PlayerHide.IsPlayerHiding) PlayerCaughtSequence.TriggerCaughtFromHide(transform);
        else PlayerCaughtSequence.TriggerCaught(transform);
        if (!wasRunning && PlayerCaughtSequence.IsRunning) OnAttack?.Invoke(this);

        attackStopTimer = attackStopDuration;
        agent.isStopped = true;
        agent.velocity = Vector3.zero;
        agent.ResetPath();
    }

    private void UpdateStatsByHeartRate()
    {
        agent.speed = isChasing ? chaseSpeed
                    : (isInvestigatingHeartRate ? heartInvestigateSpeed : patrolSpeed);
        // 심박수가 높을수록 탐지 "거리"만 증가 (FOV/LOS/Raycast 판정은 그대로)
        var hr = HeartRateController.Instance;
        detectionMultiplier = hr != null ? hr.DetectionMultiplier : 1f;
        viewRadius = baseViewRadius * detectionMultiplier;
    }

    private bool IsHeartRateOverThreshold()
    {
        var hr = HeartRateController.Instance;
        return hr != null && hr.CurrentBpm > heartRateAlertThreshold;
    }

    private bool TryGetReachablePlayerNavPoint(out Vector3 destination)
    {
        destination = transform.position;
        if (target == null || agent == null || !agent.enabled || !agent.isOnNavMesh)
            return false;

        if (!NavMesh.SamplePosition(target.position, out NavMeshHit hit, 6f, NavMesh.AllAreas))
            return false;

        NavMeshPath path = new NavMeshPath();
        if (!agent.CalculatePath(hit.position, path) || path.status == NavMeshPathStatus.PathInvalid)
            return false;

        if (path.status == NavMeshPathStatus.PathComplete)
        {
            destination = hit.position;
            return true;
        }

        // 잠긴 문 등으로 경로가 일부만 열려 있으면 도달 가능한 마지막 코너까지만 접근
        if (path.corners.Length > 0)
        {
            Vector3 reachableEnd = path.corners[path.corners.Length - 1];
            if (HorizontalDistance(transform.position, reachableEnd) > agent.stoppingDistance + 0.8f)
            {
                destination = reachableEnd;
                return true;
            }
        }
        return false;
    }

    private bool TryStartHeartRateInvestigation()
    {
        if (PlayerHide.IsPlayerHiding || GhostState.Active || heartRecheckCooldown > 0f || !IsHeartRateOverThreshold())
            return false;

        if (!TryGetReachablePlayerNavPoint(out Vector3 dest))
            return false;

        if (HorizontalDistance(transform.position, dest) <= agent.stoppingDistance + 0.55f)
            return false;

        BeginHeartRateInvestigationTo(dest);
        return true;
    }

    private void BeginHeartRateInvestigationTo(Vector3 dest)
    {
        isInvestigatingHeartRate = true;
        isScanningRoom = false;
        scanHoldTimer = 0f;
        stuckTimer = 0f;
        heartPathRetryAttempted = false;
        heartInvestigateTarget = dest;
        if (!WaitingForDoor) agent.isStopped = false;
        agent.SetDestination(heartInvestigateTarget);
    }

    private void HeartRateInvestigateBehavior()
    {
        if (WaitingForDoor)
        {
            stuckTimer = 0f;
            return;
        }

        if (agent.pathPending) return;

        // 스턴·컷신 등으로 경로만 유실되었고 아직 목표 지점에 미도달이면 한 번만 동일 목표로 재출발
        if (!agent.hasPath && !heartPathRetryAttempted && agent.pathStatus != NavMeshPathStatus.PathInvalid
            && HorizontalDistance(transform.position, heartInvestigateTarget) > agent.stoppingDistance + 0.55f)
        {
            heartPathRetryAttempted = true;
            if (agent.SetDestination(heartInvestigateTarget))
                return;
        }

        bool arrivedOrFinished = !agent.hasPath
            || agent.pathStatus == NavMeshPathStatus.PathInvalid
            || agent.remainingDistance <= agent.stoppingDistance + 0.35f;

        if (arrivedOrFinished)
        {
            stuckTimer = 0f;

            // 도착 시점에도 여전히 120 초과이고 숨지 않았다면 그 시점의 플레이어 위치로 재이동
            if (!PlayerHide.IsPlayerHiding && IsHeartRateOverThreshold()
                && TryGetReachablePlayerNavPoint(out Vector3 nextDest)
                && HorizontalDistance(transform.position, nextDest) > agent.stoppingDistance + 0.55f)
            {
                BeginHeartRateInvestigationTo(nextDest);
                return;
            }

            FinishHeartRateInvestigation(scanRoom: true, cooldown: 0.75f);
            return;
        }

        if (agent.velocity.sqrMagnitude < 0.05f)
        {
            stuckTimer += Time.deltaTime;
            if (stuckTimer >= 1.2f)
                FinishHeartRateInvestigation(scanRoom: false, cooldown: 1.0f);
        }
        else
        {
            stuckTimer = 0f;
        }
    }

    private void FinishHeartRateInvestigation(bool scanRoom, float cooldown)
    {
        isInvestigatingHeartRate = false;
        stuckTimer = 0f;
        heartRecheckCooldown = cooldown;
        RecordVisitedPoint(transform.position);
        if (scanRoom) TryStartOpenRoomScan();
        else PickSmartPatrolPoint();
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private void SmartPatrolBehavior()
    {
        if (isScanningRoom)
        {
            agent.isStopped = true;
            agent.velocity = Vector3.zero;

            if (currentScanIndex < scanRotations.Count)
            {
                Quaternion targetRot = scanRotations[currentScanIndex];
                transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);

                if (Quaternion.Angle(transform.rotation, targetRot) < 2.5f)
                {
                    scanHoldTimer += Time.deltaTime;
                    if (scanHoldTimer >= 0.4f)
                    {
                        scanHoldTimer = 0f;
                        currentScanIndex++;
                    }
                }
            }
            else
            {
                isScanningRoom = false;
                agent.isStopped = false;
                PickSmartPatrolPoint();
            }
            return;
        }

        // 문이 열리길 기다리는 동안은 '막힘'으로 보지 않는다 (경로를 강제로 바꾸지 않음)
        if (WaitingForDoor)
        {
            stuckTimer = 0f;
            return;
        }

        if (!agent.pathPending && agent.velocity.sqrMagnitude < 0.05f)
        {
            stuckTimer += Time.deltaTime;
            if (stuckTimer >= 0.7f)
            {
                stuckTimer = 0f;
                PickSmartPatrolPoint();
                return;
            }
        }
        else
        {
            stuckTimer = 0f;
        }

        if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.35f)
        {
            RecordVisitedPoint(transform.position);
            TryStartOpenRoomScan();
        }
    }

    private void RecordVisitedPoint(Vector3 pos)
    {
        if (visitedHistory.Count > 0)
        {
            float distFromLast = Vector3.Distance(pos, visitedHistory[visitedHistory.Count - 1]);
            if (distFromLast < 5f) return;
        }

        visitedHistory.Add(pos);
        if (visitedHistory.Count > MAX_HISTORY)
        {
            visitedHistory.RemoveAt(0);
        }
    }

    private void TryStartOpenRoomScan()
    {
        Vector3 eyePos = transform.position + Vector3.up * 0.8f;

        if (Physics.Raycast(eyePos, transform.forward, out RaycastHit forwardHit, 2.5f))
        {
            // 앞이 통과 가능한 일반 문이면 벽으로 보지 않는다 (문을 열고 지나가야 함)
            DoorPair hitDoor = forwardHit.collider.GetComponentInParent<DoorPair>();
            if (hitDoor == null || !hitDoor.isPassableDoor || hitDoor.IsLocked)
            {
                PickSmartPatrolPoint();
                return;
            }
        }

        if (NavMesh.FindClosestEdge(transform.position, out NavMeshHit edgeHit, NavMesh.AllAreas))
        {
            if (edgeHit.distance < 1.3f)
            {
                PickSmartPatrolPoint();
                return;
            }
        }

        scanRotations.Clear();
        float[] checkAngles = { -60f, 60f };

        foreach (float angle in checkAngles)
        {
            Quaternion rot = transform.rotation * Quaternion.Euler(0f, angle, 0f);
            Vector3 dir = rot * Vector3.forward;

            if (!Physics.Raycast(eyePos, dir, 3.0f))
            {
                scanRotations.Add(rot);
            }
        }

        if (scanRotations.Count > 0)
        {
            isScanningRoom = true;
            currentScanIndex = 0;
            scanHoldTimer = 0f;
        }
        else
        {
            PickSmartPatrolPoint();
        }
    }

    private void PickSmartPatrolPoint()
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh) return;

        Vector3 bestPoint = transform.position;
        float bestScore = float.MinValue;

        for (int i = 0; i < 24; i++)
        {
            float angle = i * (360f / 24f) + Random.Range(-10f, 10f);
            Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            float dist = Random.Range(10f, patrolRadius);

            Vector3 candidate = transform.position + dir * dist;

            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 6f, NavMesh.AllAreas))
            {
                float wallDist = 0f;
                if (NavMesh.FindClosestEdge(hit.position, out NavMeshHit edgeHit, NavMesh.AllAreas))
                {
                    wallDist = edgeHit.distance;
                }
                if (wallDist < 0.8f) continue;

                NavMeshPath path = new NavMeshPath();
                if (!agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete)
                    continue;

                float pathLength = GetPathLength(path);
                if (pathLength < 6f) continue;

                float visitPenalty = 0f;
                for (int h = 0; h < visitedHistory.Count; h++)
                {
                    float distToVisited = Vector3.Distance(hit.position, visitedHistory[h]);
                    if (distToVisited < visitedRoomRadius)
                    {
                        float recencyWeight = 1f + ((float)h / visitedHistory.Count) * 2f;
                        visitPenalty += (visitedRoomRadius - distToVisited) * 25f * recencyWeight;
                    }
                }

                float score = (pathLength * 2.5f) + (wallDist * 3f) - visitPenalty;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPoint = hit.position;
                }
            }
        }

        if (bestScore == float.MinValue)
        {
            if (visitedHistory.Count > 2)
                visitedHistory.RemoveRange(0, visitedHistory.Count / 2);
            else
                visitedHistory.Clear();

            Vector2 rand = Random.insideUnitCircle.normalized * 12f;
            Vector3 fallback = transform.position + new Vector3(rand.x, 0f, rand.y);
            if (NavMesh.SamplePosition(fallback, out NavMeshHit hit, 8f, NavMesh.AllAreas))
            {
                bestPoint = hit.position;
            }
        }

        agent.SetDestination(bestPoint);
    }

    private float GetPathLength(NavMeshPath path)
    {
        float length = 0f;
        if (path.corners.Length < 2) return length;

        for (int i = 0; i < path.corners.Length - 1; i++)
        {
            length += Vector3.Distance(path.corners[i], path.corners[i + 1]);
        }
        return length;
    }

    private bool IsPlayerInSight()
    {
        if (target == null) return false;
        // 플레이어가 캐비넷에 숨어 있으면 감지 불가
        if (PlayerHide.IsPlayerHiding) return false;
        return SeesPlayerIgnoringHide();
    }

    private bool SeesPlayerIgnoringHide()
    {
        if (target == null || GhostState.Active) return false;

        Vector3 dirToTarget = target.position - transform.position;
        dirToTarget.y = 0;
        float distToPlayer = dirToTarget.magnitude;

        Vector3 rayOrigin = transform.position + Vector3.up * 1.0f;
        Vector3 targetCenter = target.position + Vector3.up * 1.0f;
        Vector3 rayDir = (targetCenter - rayOrigin).normalized;
        float dist = Vector3.Distance(rayOrigin, targetCenter);

        // 360도 감지: 방향과 무관하게 '감지 거리' 안이면 후보 → Line of Sight(벽/문/장애물) 통과 시 감지.
        // 감지 거리 = max(심박수 연동 시야 거리, 근접 반경). (둘 다 HeartRateController.DetectionMultiplier 반영)
        float range = Mathf.Max(viewRadius, CurrentCloseRadius);
        if (distToPlayer <= range)
        {
            if (limitToFov && distToPlayer > CurrentCloseRadius)
            {
                float angle = Vector3.Angle(transform.forward, dirToTarget.normalized);
                if (angle > viewAngle / 2f) return false;
            }
            if (HasClearRaycast(rayOrigin, rayDir, dist))
                return true;
        }
        return false;
    }

    private bool HasClearRaycast(Vector3 rayOrigin, Vector3 rayDir, float dist)
    {
        RaycastHit[] hits = Physics.RaycastAll(rayOrigin, rayDir, dist);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (var hit in hits)
        {
            if (hit.transform == transform || hit.transform.IsChildOf(transform)) continue;
            if (hit.collider.isTrigger) continue;

            if (hit.transform == target || hit.transform.IsChildOf(target))
            {
                return true;
            }
            return false;
        }
        return false;
    }

    private void UpdateMonsterColor()
    {
        for (int i = 0; i < monsterMaterials.Count; i++)
        {
            Material mat = monsterMaterials[i];
            if (mat == null) continue;

            Color targetColor = isChasing ? chaseColor : originalColors[i];

            if (mat.HasProperty("_BaseColor"))
            {
                Color current = mat.GetColor("_BaseColor");
                mat.SetColor("_BaseColor", Color.Lerp(current, targetColor, Time.deltaTime * colorChangeSpeed));
            }
            if (mat.HasProperty("_Color"))
            {
                mat.color = Color.Lerp(mat.color, targetColor, Time.deltaTime * colorChangeSpeed);
            }
        }
    }

    /// <summary>
    /// 감지 범위 표시(LineRenderer 등)는 게임 화면/빌드에 절대 나오면 안 된다.
    /// 구버전 씬에 남아 있는 LineRenderer / ProximityRangeIndicator 를 런타임에 제거한다.
    /// 개발용 시각화는 Scene View 전용 OnDrawGizmosSelected 로만 제공한다.
    /// </summary>
    private void RemoveRangeVisuals()
    {
        foreach (var lr in GetComponentsInChildren<LineRenderer>(true))
            Destroy(lr);
        var prox = transform.Find("ProximityRangeIndicator");
        if (prox != null) Destroy(prox.gameObject);
    }

#if UNITY_EDITOR
    // Scene View 에서 몬스터를 선택했을 때만 보이는 개발용 Gizmo (Game View / 빌드에는 그려지지 않는다).
    private void OnDrawGizmosSelected()
    {
        float mul = Application.isPlaying ? detectionMultiplier : 1f;
        Gizmos.color = new Color(1f, 0.65f, 0.15f, 0.6f);
        UnityEditor.Handles.color = Gizmos.color;
        UnityEditor.Handles.DrawWireDisc(transform.position + Vector3.up * 0.05f, Vector3.up, closeDetectRadius * mul);
        float r = baseViewRadius * mul;
        UnityEditor.Handles.color = new Color(1f, 1f, 0.3f, 0.6f);
        Vector3 l = Quaternion.Euler(0, -viewAngle / 2f, 0) * transform.forward;
        UnityEditor.Handles.DrawWireArc(transform.position + Vector3.up * 0.05f, Vector3.up, l, viewAngle, r);
        UnityEditor.Handles.DrawLine(transform.position, transform.position + l * r);
        UnityEditor.Handles.DrawLine(transform.position, transform.position + Quaternion.Euler(0, viewAngle / 2f, 0) * transform.forward * r);
    }
#endif
}
