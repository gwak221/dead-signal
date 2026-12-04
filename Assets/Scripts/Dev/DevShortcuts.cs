#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// 개발/촬영용 단축키 (Editor / Development Build 전용 — Release 빌드에는 컴파일되지 않는다). 씬 배치 없이 자동 생성.
///   F1      튜토리얼 비콘 활성화 + 시작방 문 잠금 해제
///   F2~F5   메인 비콘: 최초 스폰에서 실제 이동 경로가 가까운 순서 (F2 가장 가까움 … F5 가장 멂)
///   F6/F7   Monster 1 / Monster 2 를 플레이어 근처로 소환 (씬의 기존 개체를 옮기므로 중복 생성 없음)
///   F8      유령 모드: 스텔스 + 무적 + 벽 통과 + 비행 (WASD, Space 상승, Ctrl 하강, Shift 고속)
///   F9/F10  UI 숨김 / 전체 음소거 (DevCapture)
/// </summary>
[DefaultExecutionOrder(50)] // FirstPersonController.Update(시선) 다음
public class DevShortcuts : MonoBehaviour
{
    const float GhostFastMultiplier = 3f;
    const float MaxReleaseDrift = 4f;   // 유령 모드 해제 시 현재 위치에서 이만큼 안의 안전한 바닥을 찾는다

    // 스폰 기준 경로를 계산할 수 없을 때만 쓰는 순서 (DeadSignal_Main 에서 측정: 58 / 93 / 104 / 146 m)
    static readonly string[] FallbackOrder = { "control_panel_002", "control_panel_001", "control_panel_004", "control_panel_003" };

    static DevShortcuts instance;

    readonly List<Beacon> mainBeacons = new List<Beacon>();   // [0] = F2 … [3] = F5
    Vector3 spawnPos;
    Vector3 ghostEnterPos;
    Vector3 ghostVelocity;

    public IReadOnlyList<Beacon> MainBeacons => mainBeacons;
    public static DevShortcuts Instance => instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("DevShortcuts");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<DevShortcuts>();
        instance.InitScene();
    }

    void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;
    void OnSceneLoaded(Scene s, LoadSceneMode m) => InitScene();

    /// <summary>씬 로드 직후(잠긴 문의 NavMesh carve 가 반영되기 전)에 비콘 순서를 확정한다.</summary>
    void InitScene()
    {
        GhostState.Active = false;
        var fpc = FindFirstObjectByType<FirstPersonController>();
        var spawn = GameObject.Find("PlayerSpawn");
        spawnPos = spawn != null ? spawn.transform.position : (fpc != null ? fpc.transform.position : Vector3.zero);

        mainBeacons.Clear();
        foreach (var b in FindObjectsByType<Beacon>(FindObjectsSortMode.None))
            if (!b.isTutorial) mainBeacons.Add(b);
        if (mainBeacons.Count == 0) return;

        var length = new Dictionary<Beacon, float>();
        bool allMeasured = true;
        foreach (var b in mainBeacons)
        {
            if (TryBeaconDistance(spawnPos, b, out float d)) length[b] = d;
            else allMeasured = false;
        }

        if (allMeasured) mainBeacons.Sort((a, b) => length[a].CompareTo(length[b]));
        else mainBeacons.Sort((a, b) => FallbackRank(a).CompareTo(FallbackRank(b)));

        var log = new System.Text.StringBuilder("[Dev] 비콘 단축키 (" + (allMeasured ? "스폰 경로 거리" : "고정 순서") + "):");
        for (int i = 0; i < mainBeacons.Count; i++)
            log.Append("  F").Append(i + 2).Append('=').Append(mainBeacons[i].name)
               .Append(allMeasured ? " (" + length[mainBeacons[i]].ToString("F0") + "m)" : "");
        Debug.Log(log.ToString());
    }

    static int FallbackRank(Beacon b)
    {
        int i = System.Array.IndexOf(FallbackOrder, b.name);
        return i < 0 ? FallbackOrder.Length : i;
    }

    /// <summary>비콘은 벽에 붙어 있어 가장 가까운 NavMesh 가 벽 뒤일 수 있다: 사방의 지점 중 경로가 이어지는 가장 짧은 거리.</summary>
    static bool TryBeaconDistance(Vector3 from, Beacon beacon, out float length)
    {
        length = float.MaxValue;
        Vector3 c = beacon.transform.position;
        foreach (var offset in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            if (TryPathLength(from, c + offset * 1.1f, 0.8f, out float d) && d < length) length = d;
        return length < float.MaxValue;
    }

    static bool TryPathLength(Vector3 from, Vector3 to, float toRadius, out float length)
    {
        length = 0f;
        to.y = from.y;
        if (!NavMesh.SamplePosition(from, out NavMeshHit a, 3f, NavMesh.AllAreas)) return false;
        if (!NavMesh.SamplePosition(to, out NavMeshHit b, toRadius, NavMesh.AllAreas)) return false;
        var path = new NavMeshPath();
        if (!NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return false;
        for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
        return true;
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && !GameMenuManager.MenuOpen && !GameProgress.IsEnded)
        {
            if (kb.f8Key.wasPressedThisFrame) SetGhost(!GhostState.Active);
            else if (kb.f1Key.wasPressedThisFrame) ActivateTutorialBeacon();
            else if (kb.f2Key.wasPressedThisFrame) ActivateMainBeacon(0);
            else if (kb.f3Key.wasPressedThisFrame) ActivateMainBeacon(1);
            else if (kb.f4Key.wasPressedThisFrame) ActivateMainBeacon(2);
            else if (kb.f5Key.wasPressedThisFrame) ActivateMainBeacon(3);
            else if (kb.f6Key.wasPressedThisFrame) SummonMonster1();
            else if (kb.f7Key.wasPressedThisFrame) SummonMonster2();
        }
        if (GhostState.Active) TickGhost(kb);
    }

    static bool CutscenePlaying =>
        ExitCutsceneController.IsPlaying || Monster2ReleaseSequence.IsPlaying || TutorialMonsterIntroSequence.IsPlaying;

    static bool Busy => CutscenePlaying || PlayerCaughtSequence.IsRunning;

    static void Notice(string text)
    {
        HudToast.Show("Dev", text, 1.5f, 230f, 1);
        Debug.Log("[Dev] " + text);
    }

    // ───────────────────────── 비콘 ─────────────────────────

    public void ActivateTutorialBeacon()
    {
        if (Busy) return;
        foreach (var b in FindObjectsByType<Beacon>(FindObjectsSortMode.None))
        {
            if (!b.isTutorial) continue;
            Notice(b.DebugComplete() ? "F1  TUTORIAL BEACON / DOOR UNLOCKED" : "F1  ALREADY ACTIVE");
            return;
        }
    }

    public void ActivateMainBeacon(int index)
    {
        if (Busy || index < 0 || index >= mainBeacons.Count || mainBeacons[index] == null) return;
        if (SkillCheckManager.Instance != null && SkillCheckManager.Instance.IsActive) return;
        if (BeaconPipeQte.IsOpen) return;
        string key = "F" + (index + 2);
        Notice(mainBeacons[index].DebugComplete()
            ? key + "  BEACON " + GameProgress.ActiveBeacons + " / " + GameProgress.RequiredBeacons
            : key + "  ALREADY ACTIVE");
    }

    // ───────────────────────── 몬스터 소환 ─────────────────────────

    public void SummonMonster1()
    {
        if (Busy) return;
        var monster = FindFirstObjectByType<MonsterChase>(FindObjectsInactive.Include);
        if (monster == null || !TryFindSummonSpot(out Vector3 pos, out Quaternion rot)) { Notice("F6  NO SUMMON SPOT"); return; }
        var intro = FindFirstObjectByType<TutorialMonsterIntroSequence>();
        if (intro != null && !intro.DebugReleaseMonster()) return;   // 식사 대기 상태였다면 먼저 해제
        monster.gameObject.SetActive(true);
        monster.Relocate(pos, rot);
        Notice("F6  MONSTER 1");
    }

    public void SummonMonster2()
    {
        if (Busy) return;
        var hound = FindFirstObjectByType<MonsterHoundAI>(FindObjectsInactive.Include);
        if (hound == null || !TryFindSummonSpot(out Vector3 pos, out Quaternion rot)) { Notice("F7  NO SUMMON SPOT"); return; }
        hound.gameObject.SetActive(true);
        var release = FindFirstObjectByType<Monster2ReleaseSequence>();
        if (release != null && !release.DebugReleaseForSummon()) return;   // 침대더미 뒤 잠금 상태였다면 먼저 해제
        hound.enabled = true;
        hound.Relocate(pos, rot);
        Notice("F7  MONSTER 2");
    }

    /// <summary>플레이어 앞쪽의, 벽에 가리지 않는 NavMesh 지점. 앞이 막혀 있으면 옆/뒤를 찾는다.</summary>
    bool TryFindSummonSpot(out Vector3 pos, out Quaternion rot)
    {
        pos = default; rot = Quaternion.identity;
        var fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return false;
        Vector3 origin = fpc.transform.position;
        origin.y = spawnPos.y;   // 유령 모드로 떠 있어도 바닥 기준
        Vector3 fwd = fpc.transform.forward;
        float[] distances = { 7f, 9f, 5f, 11f, 3.5f };
        float[] angles = { 0f, 20f, -20f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };

        for (int pass = 0; pass < 2; pass++)   // 0: 시야가 트인 곳, 1: 아무 NavMesh
            foreach (float a in angles)
                foreach (float d in distances)
                {
                    Vector3 c = origin + Quaternion.Euler(0f, a, 0f) * fwd * d;
                    if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 0.8f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(hit.position.y - origin.y) > 0.8f) continue;
                    if (pass == 0 && Physics.Linecast(origin + Vector3.up * 1.2f, hit.position + Vector3.up * 1.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    pos = hit.position;
                    Vector3 look = origin - pos; look.y = 0f;
                    if (look.sqrMagnitude > 0.01f) rot = Quaternion.LookRotation(look);
                    return true;
                }
        return false;
    }

    // ───────────────────────── 유령 모드 ─────────────────────────

    public void SetGhost(bool on)
    {
        if (on == GhostState.Active) return;
        var fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null) return;
        var cc = fpc.GetComponent<CharacterController>();

        if (on)
        {
            if (Busy) return;
            if (PlayerHide.IsPlayerHiding) PlayerHide.Instance.Exit();
            else if (!fpc.ControlsEnabled) return;   // QTE/포스터 보기 등 다른 연출이 조작을 쥐고 있음
            ghostEnterPos = fpc.transform.position;
            ghostVelocity = Vector3.zero;
            GhostState.Active = true;
            if (cc != null) cc.enabled = false;
            foreach (var m in FindObjectsByType<MonsterChase>(FindObjectsInactive.Include, FindObjectsSortMode.None)) m.ForgetPlayer();
            foreach (var h in FindObjectsByType<MonsterHoundAI>(FindObjectsInactive.Include, FindObjectsSortMode.None)) h.ForgetPlayer();
            Notice("GHOST MODE ON");
        }
        else
        {
            GhostState.Active = false;
            if (!PlayerHide.IsPlayerHiding)
            {
                if (cc != null) cc.enabled = false;
                fpc.transform.position = FindSafePosition(fpc.transform.position, cc);
                Physics.SyncTransforms();
                if (cc != null) cc.enabled = true;
            }
            Notice("GHOST MODE OFF");
        }
    }

    void TickGhost(Keyboard kb)
    {
        if (kb == null || Time.timeScale <= 0f) return;
        var fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc == null || !fpc.ControlsEnabled) { ghostVelocity = Vector3.zero; return; }
        var cc = fpc.GetComponent<CharacterController>();
        if (cc != null && cc.enabled) cc.enabled = false;   // 숨기 해제 등으로 다시 켜진 경우

        Vector3 input = Vector3.zero;
        if (kb.wKey.isPressed) input.z += 1f;
        if (kb.sKey.isPressed) input.z -= 1f;
        if (kb.dKey.isPressed) input.x += 1f;
        if (kb.aKey.isPressed) input.x -= 1f;
        if (kb.spaceKey.isPressed) input.y += 1f;
        if (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) input.y -= 1f;

        float speed = fpc.moveSpeed * (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed ? GhostFastMultiplier : 1f);
        Transform t = fpc.transform;
        Vector3 want = (t.right * input.x + t.forward * input.z + Vector3.up * input.y);
        want = Vector3.ClampMagnitude(want, 1f) * speed;
        ghostVelocity = Vector3.Lerp(ghostVelocity, want, 1f - Mathf.Exp(-14f * Time.deltaTime));
        t.position += ghostVelocity * Time.deltaTime;
    }

    /// <summary>해제 위치: 현재 자리의 바닥 → 주변의 안전한 바닥 → 유령 모드를 켠 자리 → 스폰.</summary>
    Vector3 FindSafePosition(Vector3 current, CharacterController cc)
    {
        float radius = cc != null ? cc.radius : 0.3f;
        float height = cc != null ? cc.height : 1.8f;
        Vector3 floor = new Vector3(current.x, spawnPos.y, current.z);

        for (float r = 0f; r <= MaxReleaseDrift; r += 0.5f)
        {
            int steps = r <= 0f ? 1 : 12;
            for (int i = 0; i < steps; i++)
            {
                Vector3 c = floor + Quaternion.Euler(0f, i * 360f / steps, 0f) * Vector3.forward * r;
                if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 0.7f, NavMesh.AllAreas)) continue;
                if (Mathf.Abs(hit.position.y - spawnPos.y) > 0.6f) continue;
                // NavMesh 는 벽에서 여유를 두므로, 현재 자리가 비어 있으면 가로 위치는 그대로 둔다
                Vector3 p = new Vector3(c.x, hit.position.y, c.z);
                if (!IsFree(p, radius, height)) p = hit.position;
                if (IsFree(p, radius, height) && IsReachable(hit.position)) return p + Vector3.up * 0.05f;
            }
        }
        return IsFree(ghostEnterPos, radius, height) ? ghostEnterPos : spawnPos;
    }

    static bool IsFree(Vector3 feet, float radius, float height) =>
        !Physics.CheckCapsule(feet + Vector3.up * (radius + 0.12f), feet + Vector3.up * (height - radius), radius, ~0, QueryTriggerInteraction.Ignore)
        && Physics.Raycast(feet + Vector3.up * 0.5f, Vector3.down, 1f, ~0, QueryTriggerInteraction.Ignore);

    /// <summary>맵과 끊긴 NavMesh 조각(가구 위, 벽 속)을 거른다: 스폰/진입 지점/비콘 중 하나까지 경로가 이어져야 한다.</summary>
    bool IsReachable(Vector3 p)
    {
        if (TryPathLength(p, spawnPos, 1f, out _) || TryPathLength(p, ghostEnterPos, 1f, out _)) return true;
        foreach (var b in mainBeacons)
            if (b != null && TryBeaconDistance(p, b, out _)) return true;
        return false;
    }
}
#endif
