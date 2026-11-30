using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// ③ 추격 효과: 괴물(MonsterChase.IsChasing / MonsterHoundAI.IsChasingPlayer)이 추격하는 동안
/// 색수차가 강해지고 시야각(FOV)이 좁아진다.
/// - 씬에 붙일 필요 없음. 플레이 시작 시 스스로 생성된다 (씬 수정 X).
/// - 색수차: 런타임 Volume 의 weight(0~1) 로 HorrorLightingApplier 기본값과 섞는다.
/// - FOV: 카메라 FOV 에 "줄인 만큼"만 더하고 빼므로 원래 FOV 값을 덮어쓰지 않는다.
///   포스터/문서 확대 중에는 그쪽이 FOV 를 저장·복원하므로 건드리지 않는다.
/// - 잡힘 연출 / 컷씬 / 결말 / 타이틀 중에는 꺼진다.
/// - 이 폴더(Assets/ScreenFX/Chase)만으로 동작하며 다른 화면 효과에 의존하지 않는다.
/// </summary>
public class ChaseFx : MonoBehaviour
{
    static ChaseFx instance;

    /// <summary>현재 적용 중인 추격 세기 0~1.</summary>
    public static float Intensity => instance != null ? instance.current : 0f;

    public ChaseFxSettings settings;

    const float RescanInterval = 2f;

    Volume volume;
    VolumeProfile profile;
    ChromaticAberration chromatic;

    readonly List<MonsterChase> chasers = new List<MonsterChase>();
    readonly List<MonsterHoundAI> hounds = new List<MonsterHoundAI>();
    float nextScan;

    Camera cam;
    float appliedFovDelta;   // 지금 카메라 FOV 에 더해 둔 값 (음수 = 좁아짐)

    bool chasing;
    float lastChaseTime = -999f;
    float current;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("[ScreenFX] Chase");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ChaseFx>();
    }

    void Awake()
    {
        if (settings == null) settings = ChaseFxSettings.Load();

        volume = gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.weight = 0f;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "ChaseFx (Runtime)";
        profile.hideFlags = HideFlags.HideAndDontSave;
        chromatic = profile.Add<ChromaticAberration>(false);
        volume.sharedProfile = profile;
        ApplyVolume();
    }

    void OnDisable() => RemoveFov();

    void OnDestroy()
    {
        if (profile != null) Destroy(profile);
        if (instance == this) instance = null;
    }

    void Update()
    {
        var s = settings;
        if (s == null) return;

        if (Time.unscaledTime >= nextScan) { nextScan = Time.unscaledTime + RescanInterval; Rescan(); }

        chasing = AnyChasing();
        if (chasing) lastChaseTime = Time.time;
        bool active = chasing || Time.time - lastChaseTime < s.endGraceTime;

        bool on = s.effectEnabled && active && !Suppressed();
        float rate = on ? 1f / s.fadeInTime : 1f / s.fadeOutTime;
        current = Mathf.MoveTowards(current, on ? 1f : 0f, rate * Time.unscaledDeltaTime);
        ApplyVolume();
    }

    // FOV 는 다른 스크립트의 Update 이후에 적용
    void LateUpdate()
    {
        if (settings == null) return;

        if (cam == null || !cam.isActiveAndEnabled)
        {
            var next = FindCamera();
            if (next != cam) { RemoveFov(); cam = next; appliedFovDelta = 0f; }
            if (cam == null) return;
        }

        // 포스터/문서 확대 중: 그쪽이 FOV 를 저장했다가 그대로 복원하므로 손대지 않는다.
        if (PosterInspect.IsInspecting) return;

        float want = -settings.fovReduction * Smooth(current);
        float baseFov = cam.fieldOfView - appliedFovDelta;
        cam.fieldOfView = baseFov + want;
        appliedFovDelta = want;
    }

    void RemoveFov()
    {
        if (cam != null && appliedFovDelta != 0f && !PosterInspect.IsInspecting)
            cam.fieldOfView -= appliedFovDelta;
        appliedFovDelta = 0f;
    }

    static float Smooth(float x) => x * x * (3f - 2f * x);

    static Camera FindCamera()
    {
        var fpc = FindFirstObjectByType<FirstPersonController>();
        if (fpc != null && fpc.playerCamera != null) return fpc.playerCamera;
        return Camera.main;
    }

    static bool Suppressed() =>
        PlayerCaughtSequence.IsRunning || ExitCutsceneController.IsPlaying || Monster2ReleaseSequence.IsPlaying
        || GameProgress.IsEnded || GameMenuManager.InTitle;

    void Rescan()
    {
        foreach (var c in FindObjectsByType<MonsterChase>(FindObjectsSortMode.None))
            if (!chasers.Contains(c)) chasers.Add(c);
        foreach (var h in FindObjectsByType<MonsterHoundAI>(FindObjectsSortMode.None))
            if (!hounds.Contains(h)) hounds.Add(h);
    }

    bool AnyChasing()
    {
        bool any = false;
        for (int i = chasers.Count - 1; i >= 0; i--)
        {
            var c = chasers[i];
            if (c == null) { chasers.RemoveAt(i); continue; }
            if (c.isActiveAndEnabled && c.IsChasing) any = true;
        }
        for (int i = hounds.Count - 1; i >= 0; i--)
        {
            var h = hounds[i];
            if (h == null) { hounds.RemoveAt(i); continue; }
            if (h.isActiveAndEnabled && h.IsChasingPlayer) any = true;
        }
        return any;
    }

    // 매 프레임 설정값을 다시 넣어 플레이 중 인스펙터 수정이 바로 보이게 한다.
    void ApplyVolume()
    {
        var s = settings;
        float w = Smooth(current);
        volume.priority = s.volumePriority;
        volume.weight = w;
        volume.enabled = w > 0.0001f;
        chromatic.intensity.Override(s.chromaticAberration);
    }

    void OnGUI()
    {
        if (settings == null || !settings.showDebug) return;
        GUI.Label(new Rect(10, 30, 500, 22),
            $"[Chase] 추격 {(chasing ? "O" : "X")}  세기 {current:0.00}  FOV {(cam != null ? cam.fieldOfView : 0f):0.0} ({appliedFovDelta:+0.0;-0.0;0})");
    }
}
