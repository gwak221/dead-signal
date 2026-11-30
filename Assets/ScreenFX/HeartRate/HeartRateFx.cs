using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// ④ 심박 효과: HeartRateController.CurrentBpm 이 안정 → 최대로 오를수록
/// 터널 시야(화면 가장자리부터 좁아지는 어둠) + 미세한 흐림(Gaussian DoF)이 강해진다.
/// - 씬에 붙일 필요 없음. 플레이 시작 시 스스로 생성된다 (씬 수정 X).
/// - 터널 시야는 Volume 비네트가 아니라 별도 UI 오버레이라서 ② 근접 비네트와 겹쳐 덮어쓰지 않는다.
///   HUD 보다 아래(sortingOrder -120)에 그려 슬롯/텍스트를 가리지 않는다.
/// - 흐림은 런타임 Volume 의 weight(0~1) 로 섞는다.
/// - 잡힘 연출 / 컷씬 / 결말 / 타이틀 중에는 꺼진다.
/// - 이 폴더(Assets/ScreenFX/HeartRate)만으로 동작하며 다른 화면 효과에 의존하지 않는다.
/// </summary>
public class HeartRateFx : MonoBehaviour
{
    static HeartRateFx instance;

    /// <summary>현재 적용 중인 심박 세기 0~1.</summary>
    public static float Intensity => instance != null ? instance.current : 0f;

    public HeartRateFxSettings settings;

    Volume volume;
    VolumeProfile profile;
    DepthOfField dof;

    Canvas canvas;
    Image tunnel;
    Texture2D tunnelTex;
    float builtInner = -1f, builtOuter = -1f;

    float target;
    float current;
    float beatPhase;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("[ScreenFX] HeartRate");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<HeartRateFx>();
    }

    void Awake()
    {
        if (settings == null) settings = HeartRateFxSettings.Load();

        volume = gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.weight = 0f;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "HeartRateFx (Runtime)";
        profile.hideFlags = HideFlags.HideAndDontSave;
        dof = profile.Add<DepthOfField>(false);
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        volume.sharedProfile = profile;

        BuildOverlay();
        Apply();
    }

    void OnDestroy()
    {
        if (profile != null) Destroy(profile);
        if (tunnel != null && tunnel.sprite != null) Destroy(tunnel.sprite);
        if (tunnelTex != null) Destroy(tunnelTex);
        if (instance == this) instance = null;
    }

    void Update()
    {
        var s = settings;
        if (s == null) return;

        var hr = HeartRateController.Instance;
        float bpm = hr != null ? hr.CurrentBpm : 0f;
        float t = hr != null && hr.MaxBpm > hr.RestingBpm
            ? Mathf.Clamp01(Mathf.InverseLerp(hr.RestingBpm, hr.MaxBpm, bpm))
            : 0f;
        target = Mathf.Clamp01(s.response.Evaluate(t));

        bool on = s.effectEnabled && hr != null && !Suppressed();
        current = Mathf.MoveTowards(current, on ? target : 0f, s.followSpeed * Time.unscaledDeltaTime);

        // 심장 박동 (일시정지 중엔 멈춤)
        if (bpm > 0f) beatPhase = Mathf.Repeat(beatPhase + Time.deltaTime * bpm / 60f, 1f);

        Apply();
    }

    static bool Suppressed() =>
        PlayerCaughtSequence.IsRunning || ExitCutsceneController.IsPlaying || Monster2ReleaseSequence.IsPlaying
        || GameProgress.IsEnded || GameMenuManager.InTitle;

    // 매 프레임 설정값을 다시 넣어 플레이 중 인스펙터 수정이 바로 보이게 한다.
    void Apply()
    {
        var s = settings;

        // ── 흐림 ──
        float w = current * s.blurStrength;
        volume.priority = s.volumePriority;
        volume.weight = w;
        volume.enabled = w > 0.0001f;
        dof.gaussianStart.Override(s.blurStart);
        dof.gaussianEnd.Override(Mathf.Max(s.blurStart + 0.01f, s.blurEnd));
        dof.gaussianMaxRadius.Override(s.blurMaxRadius);

        // ── 터널 시야 ──
        if (tunnel == null) return;
        if (!Mathf.Approximately(builtInner, s.tunnelInner) || !Mathf.Approximately(builtOuter, s.tunnelOuter))
            RebuildTunnelSprite();
        canvas.sortingOrder = s.sortingOrder;

        // 박동: 뛰는 순간 짧게 조였다가 풀린다
        float beat = Mathf.Exp(-beatPhase * 8f);
        float k = current * (1f + s.beatPulse * beat);
        float scale = Mathf.Lerp(1f, s.tunnelScaleAtMax, Mathf.Clamp01(k));
        tunnel.rectTransform.localScale = new Vector3(scale, scale, 1f);
        var c = s.tunnelColor;
        c.a = s.tunnelOpacity * Mathf.Clamp01(k);
        tunnel.color = c;
        tunnel.enabled = c.a > 0.001f;
    }

    void BuildOverlay()
    {
        var go = new GameObject("TunnelVisionCanvas");
        go.transform.SetParent(transform, false);
        canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = settings.sortingOrder;

        var imgGo = new GameObject("TunnelVision");
        imgGo.transform.SetParent(go.transform, false);
        tunnel = imgGo.AddComponent<Image>();
        tunnel.raycastTarget = false;
        tunnel.enabled = false;

        // 화면보다 2배 크게 깔아 두고 축소해서 좁힌다 (축소해도 바깥이 비지 않음).
        var rt = tunnel.rectTransform;
        rt.anchorMin = new Vector2(-0.5f, -0.5f);
        rt.anchorMax = new Vector2(1.5f, 1.5f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;

        RebuildTunnelSprite();
    }

    // 중심은 투명, 바깥은 불투명한 원형 그라데이션. 이미지가 화면의 2배라 화면 반폭 = 텍스처 반지름의 0.5.
    void RebuildTunnelSprite()
    {
        var s = settings;
        builtInner = s.tunnelInner;
        builtOuter = s.tunnelOuter;

        const int size = 256;
        if (tunnelTex == null)
        {
            tunnelTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
        }
        float inner = s.tunnelInner * 0.5f;
        float outer = Mathf.Max(inner + 0.001f, s.tunnelOuter * 0.5f);
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size * 2f - 1f;
            float v = (y + 0.5f) / size * 2f - 1f;
            float d = Mathf.Sqrt(u * u + v * v);
            float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(inner, outer, d));
            px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }
        tunnelTex.SetPixels32(px);
        tunnelTex.Apply(false);

        if (tunnel.sprite != null) Destroy(tunnel.sprite);
        tunnel.sprite = Sprite.Create(tunnelTex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    void OnGUI()
    {
        if (settings == null || !settings.showDebug) return;
        var hr = HeartRateController.Instance;
        GUI.Label(new Rect(10, 50, 500, 22),
            $"[HeartRate] BPM {(hr != null ? hr.CurrentBpm : 0f):0}  목표 {target:0.00}  적용 {current:0.00}");
    }
}
