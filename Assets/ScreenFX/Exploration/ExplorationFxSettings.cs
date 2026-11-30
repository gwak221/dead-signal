using UnityEngine;

/// <summary>
/// ① 탐색 효과 설정. 병원을 돌아다니는 평소 화면에 차가운 색 보정 + 미세 노이즈를 얹는다.
/// Resources/ExplorationFxSettings 에셋 값을 쓰며, 플레이 중 바꿔도 즉시 반영되고 플레이가 끝나도 유지된다.
/// 각 값은 "목표값"이다. 실제 화면 = HorrorLightingApplier 기본값 → 목표값 을 strength 만큼 섞은 값.
/// </summary>
[CreateAssetMenu(fileName = "ExplorationFxSettings", menuName = "Dead Signal/Screen FX/Exploration Settings")]
public class ExplorationFxSettings : ScriptableObject
{
    [Tooltip("효과 켜기/끄기 (설정 메뉴 연결용)")]
    public bool effectEnabled = true;
    [Tooltip("기본 조명 프리셋 → 아래 목표값 으로 얼마나 섞을지. 0 = 효과 없음, 1 = 목표값 그대로")]
    [Range(0f, 1f)] public float strength = 1f;
    [Tooltip("켜지고 꺼질 때 걸리는 시간(초)")]
    [Min(0.01f)] public float fadeTime = 1.5f;
    [Tooltip("HorrorLighting(10) 위, EyeDamage(50)/PlayerBlood(80) 아래")]
    public float volumePriority = 20f;

    [Header("차가운 색 보정")]
    [Tooltip("색온도. 낮을수록 푸르다 (기본 프리셋 -12)")]
    [Range(-100f, 100f)] public float temperature = -28f;
    [Tooltip("색 필터. 파랑/청록 쪽으로 (기본 프리셋 0.86, 0.97, 0.95)")]
    public Color colorFilter = new Color(0.80f, 0.91f, 1f);
    [Tooltip("채도 (기본 프리셋 -38)")]
    [Range(-100f, 100f)] public float saturation = -42f;

    [Header("미세 노이즈")]
    [Tooltip("노이즈 세기 (기본 프리셋 0.38)")]
    [Range(0f, 1f)] public float grainIntensity = 0.5f;
    [Tooltip("밝은 곳에서 노이즈가 줄어드는 정도. 높을수록 어두운 곳에만 보인다 (기본 프리셋 0.7)")]
    [Range(0f, 1f)] public float grainResponse = 0.75f;

    const string ResourceName = "ExplorationFxSettings";
    const string AssetPath = "Assets/ScreenFX/Exploration/Resources/ExplorationFxSettings.asset";

    /// <summary>Resources 에셋을 불러온다. 에디터에서 없으면 기본값 에셋을 만들어 둔다.</summary>
    public static ExplorationFxSettings Load()
    {
        var s = Resources.Load<ExplorationFxSettings>(ResourceName);
        if (s != null) return s;
        s = CreateInstance<ExplorationFxSettings>();
#if UNITY_EDITOR
        UnityEditor.AssetDatabase.CreateAsset(s, AssetPath);
        UnityEditor.AssetDatabase.SaveAssets();
#endif
        return s;
    }
}
