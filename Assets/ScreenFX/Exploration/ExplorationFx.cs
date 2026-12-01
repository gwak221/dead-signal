using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// ① 탐색 효과: 게임 중 항상 차가운 색 보정 + 미세 노이즈.
/// - 씬에 붙일 필요 없음. 플레이 시작 시 스스로 생성된다 (씬 수정 X).
/// - 런타임 Volume 하나를 만들고 weight 로 HorrorLightingApplier 기본값과 섞는다.
/// - 타이틀 화면에서는 꺼진다.
/// - 이 폴더(Assets/ScreenFX/Exploration)만으로 동작하며 다른 화면 효과에 의존하지 않는다.
/// </summary>
public class ExplorationFx : MonoBehaviour
{
    static ExplorationFx instance;

    public ExplorationFxSettings settings;

    Volume volume;
    VolumeProfile profile;
    WhiteBalance whiteBalance;
    ColorAdjustments colorAdjustments;
    FilmGrain filmGrain;
    float fade;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("[ScreenFX] Exploration");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ExplorationFx>();
    }

    void Awake()
    {
        if (settings == null) settings = ExplorationFxSettings.Load();

        volume = gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.weight = 0f;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "ExplorationFx (Runtime)";
        profile.hideFlags = HideFlags.HideAndDontSave;
        whiteBalance = profile.Add<WhiteBalance>(false);
        colorAdjustments = profile.Add<ColorAdjustments>(false);
        filmGrain = profile.Add<FilmGrain>(false);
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

        bool on = s.effectEnabled && !GameMenuManager.InTitle;
        fade = Mathf.MoveTowards(fade, on ? 1f : 0f, Time.unscaledDeltaTime / s.fadeTime);
        Apply();
    }

    // 매 프레임 설정값을 다시 넣어 플레이 중 인스펙터 수정이 바로 보이게 한다.
    void Apply()
    {
        var s = settings;
        volume.priority = s.volumePriority;
        volume.weight = s.strength * fade;
        volume.enabled = volume.weight > 0.0001f;

        whiteBalance.temperature.Override(s.temperature);
        colorAdjustments.colorFilter.Override(s.colorFilter);
        colorAdjustments.saturation.Override(s.saturation);
        filmGrain.intensity.Override(s.grainIntensity);
        filmGrain.response.Override(s.grainResponse);
    }
}
