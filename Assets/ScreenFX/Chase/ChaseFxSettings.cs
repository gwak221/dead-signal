using UnityEngine;

/// <summary>
/// ③ 추격 효과 설정. 괴물이 추격하는 동안 색수차 + 시야각(FOV) 좁아짐으로 긴박감을 준다.
/// Resources/ChaseFxSettings 에셋 값을 쓰며, 플레이 중 바꿔도 즉시 반영되고 플레이가 끝나도 유지된다.
/// </summary>
[CreateAssetMenu(fileName = "ChaseFxSettings", menuName = "Dead Signal/Screen FX/Chase Settings")]
public class ChaseFxSettings : ScriptableObject
{
    [Tooltip("효과 켜기/끄기 (설정 메뉴 연결용)")]
    public bool effectEnabled = true;
    [Tooltip("HorrorLighting(10) 위, EyeDamage(50)/PlayerBlood(80) 아래")]
    public float volumePriority = 30f;

    [Header("전환")]
    [Tooltip("추격 시작 시 효과가 차오르는 시간(초)")]
    [Min(0.01f)] public float fadeInTime = 0.8f;
    [Tooltip("추격이 끝난 뒤 효과가 사라지는 시간(초)")]
    [Min(0.01f)] public float fadeOutTime = 2.5f;
    [Tooltip("추격이 끝나도 이 시간(초) 동안은 효과를 유지 (잠깐 시야에서 놓쳤을 때 깜빡임 방지)")]
    [Min(0f)] public float endGraceTime = 1.5f;

    [Header("색수차 (최대일 때 값, 기본 프리셋 0.22)")]
    [Range(0f, 1f)] public float chromaticAberration = 0.65f;

    [Header("시야각")]
    [Tooltip("최대일 때 줄어드는 FOV(도). 카메라 원래 FOV 에서 이만큼 빠진다")]
    [Range(0f, 30f)] public float fovReduction = 8f;

    [Header("디버그")]
    [Tooltip("화면 왼쪽 위에 추격 상태/세기 표시")]
    public bool showDebug = false;

    const string ResourceName = "ChaseFxSettings";
    const string AssetPath = "Assets/ScreenFX/Chase/Resources/ChaseFxSettings.asset";

    /// <summary>Resources 에셋을 불러온다. 에디터에서 없으면 기본값 에셋을 만들어 둔다.</summary>
    public static ChaseFxSettings Load()
    {
        var s = Resources.Load<ChaseFxSettings>(ResourceName);
        if (s != null) return s;
        s = CreateInstance<ChaseFxSettings>();
#if UNITY_EDITOR
        UnityEditor.AssetDatabase.CreateAsset(s, AssetPath);
        UnityEditor.AssetDatabase.SaveAssets();
#endif
        return s;
    }
}
