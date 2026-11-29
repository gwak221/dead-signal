using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// ② 근접 효과: 가장 가까운 괴물(MonsterChase / MonsterHoundAI)과의 거리에 따라 비네트로 주변부를 어둡게 한다.
/// - 씬에 붙일 필요 없음. 플레이 시작 시 스스로 생성된다 (씬 수정 X).
/// - 런타임 Volume 하나를 만들고 weight(0~1) 로 HorrorLightingApplier 기본 비네트와 섞는다.
/// - 잡힘 연출 / 컷씬 / 결말 / 타이틀 중에는 꺼진다.
/// - 다른 스크립트는 ProximityFx.Intensity / NearestDistance 로 현재 값을 읽을 수 있다 (근접 사운드 등).
/// - 이 폴더(Assets/ScreenFX/Proximity)만으로 동작하며 다른 화면 효과에 의존하지 않는다.
/// </summary>
public class ProximityFx : MonoBehaviour
{
    static ProximityFx instance;

    /// <summary>현재 근접 세기 0~1 (억제/꺼짐 반영 전 원래 값).</summary>
    public static float Intensity => instance != null ? instance.target : 0f;
    /// <summary>가장 가까운 괴물까지 거리(m). 괴물이 없으면 무한대.</summary>
    public static float NearestDistance => instance != null ? instance.nearest : float.PositiveInfinity;

    public ProximityFxSettings settings;

    const float RescanInterval = 2f;

    Volume volume;
    VolumeProfile profile;
    Vignette vignette;

    readonly List<MonsterChase> chasers = new List<MonsterChase>();
    readonly List<MonsterHoundAI> hounds = new List<MonsterHoundAI>();
    float nextScan;
    Transform player;

    float nearest = float.PositiveInfinity;
    float target;     // 거리로 계산한 세기
    float current;    // 화면에 적용 중인 세기 (부드럽게 따라감)

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("[ScreenFX] Proximity");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ProximityFx>();
    }

    void Awake()
    {
        if (settings == null) settings = ProximityFxSettings.Load();

        volume = gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.weight = 0f;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "ProximityFx (Runtime)";
        profile.hideFlags = HideFlags.HideAndDontSave;
        vignette = profile.Add<Vignette>(false);
        volume.sharedProfile = profile;
        Apply();
    }

    void OnDestroy()
    {
        if (profile != null) Destroy(profile);
        if (instance == this) instance = null;
    }

    void Update()
    {
        var s = settings;
        if (s == null) return;

        // 씬 재로드 시 리스트는 null 로 비워지고, 주기적으로 다시 찾는다.
        if (Time.unscaledTime >= nextScan) { nextScan = Time.unscaledTime + RescanInterval; Rescan(); }

        nearest = FindNearest();
        float t = s.startDistance > s.maxDistance
            ? Mathf.InverseLerp(s.startDistance, s.maxDistance, nearest)
            : (nearest <= s.maxDistance ? 1f : 0f);
        target = Mathf.Clamp01(s.response.Evaluate(t));

        bool on = s.effectEnabled && !Suppressed();
        current = Mathf.MoveTowards(current, on ? target : 0f, s.followSpeed * Time.unscaledDeltaTime);
        Apply();
    }

    static bool Suppressed() =>
        PlayerCaughtSequence.IsRunning || ExitCutsceneController.IsPlaying || Monster2ReleaseSequence.IsPlaying
        || GameProgress.IsEnded || GameMenuManager.InTitle;

    void Rescan()
    {
        if (player == null)
        {
            var fpc = FindFirstObjectByType<FirstPersonController>();
            if (fpc != null) player = fpc.playerCamera != null ? fpc.playerCamera.transform : fpc.transform;
        }
        foreach (var c in FindObjectsByType<MonsterChase>(FindObjectsSortMode.None))
            if (!chasers.Contains(c)) chasers.Add(c);
        foreach (var h in FindObjectsByType<MonsterHoundAI>(FindObjectsSortMode.None))
            if (!hounds.Contains(h)) hounds.Add(h);
    }

    float FindNearest()
    {
        if (player == null) return float.PositiveInfinity;
        Vector3 p = player.position;
        float best = float.PositiveInfinity;
        for (int i = chasers.Count - 1; i >= 0; i--)
        {
            var c = chasers[i];
            if (c == null) { chasers.RemoveAt(i); continue; }
            if (!c.isActiveAndEnabled) continue;
            best = Mathf.Min(best, Vector3.Distance(p, c.transform.position));
        }
        for (int i = hounds.Count - 1; i >= 0; i--)
        {
            var h = hounds[i];
            if (h == null) { hounds.RemoveAt(i); continue; }
            if (!h.isActiveAndEnabled) continue;
            best = Mathf.Min(best, Vector3.Distance(p, h.transform.position));
        }
        return best;
    }

    // 매 프레임 설정값을 다시 넣어 플레이 중 인스펙터 수정이 바로 보이게 한다.
    void Apply()
    {
        var s = settings;
        volume.priority = s.volumePriority;
        volume.weight = current;
        volume.enabled = current > 0.0001f;

        vignette.intensity.Override(s.vignetteIntensity);
        vignette.smoothness.Override(s.vignetteSmoothness);
        vignette.color.Override(s.vignetteColor);
    }

    void OnGUI()
    {
        if (settings == null || !settings.showDebug) return;
        string d = float.IsInfinity(nearest) ? "-" : nearest.ToString("0.0") + "m";
        GUI.Label(new Rect(10, 10, 400, 22), $"[Proximity] 최근접 {d}  목표 {target:0.00}  적용 {current:0.00}");
    }
}
