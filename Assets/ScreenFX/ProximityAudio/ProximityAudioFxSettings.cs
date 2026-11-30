using UnityEngine;

/// <summary>
/// ⑤ 근접 사운드 효과 설정. 가장 가까운 괴물과의 거리에 따라 주변 소리가 먹먹해진다 (로우패스).
/// Resources/ProximityAudioFxSettings 에셋 값을 쓰며, 플레이 중 바꿔도 즉시 반영되고 플레이가 끝나도 유지된다.
/// </summary>
[CreateAssetMenu(fileName = "ProximityAudioFxSettings", menuName = "Dead Signal/Screen FX/Proximity Audio Settings")]
public class ProximityAudioFxSettings : ScriptableObject
{
    [Tooltip("효과 켜기/끄기 (설정 메뉴 연결용)")]
    public bool effectEnabled = true;

    [Header("거리 (직선거리, 벽 무시)")]
    [Tooltip("이 거리 안으로 들어오면 먹먹해지기 시작 (m)")]
    [Min(0f)] public float startDistance = 20f;
    [Tooltip("이 거리 이하에서 가장 먹먹함 (m)")]
    [Min(0f)] public float maxDistance = 5f;
    [Tooltip("x: 0(시작 거리)~1(최대 거리), y: 효과 세기")]
    public AnimationCurve response = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("세기가 따라가는 속도 (초당 0~1 변화량)")]
    [Min(0.01f)] public float followSpeed = 1.2f;

    [Header("로우패스")]
    [Tooltip("효과 없을 때 cutoff (Hz). 22000 = 원음")]
    [Range(1000f, 22000f)] public float openCutoff = 22000f;
    [Tooltip("가장 먹먹할 때 cutoff (Hz). 낮을수록 먹먹하다")]
    [Range(100f, 10000f)] public float muffledCutoff = 800f;

    [Header("먹먹하게 할 믹서 그룹 (이름)")]
    [Tooltip("여기 없는 그룹(Enemy / Player / UI 등)은 또렷하게 남는다")]
    public string[] muffledGroups = { "World", "Ambience", "BGM" };

    [Header("디버그")]
    [Tooltip("화면 왼쪽 위에 거리/cutoff 표시")]
    public bool showDebug = false;

    const string ResourceName = "ProximityAudioFxSettings";
    const string AssetPath = "Assets/ScreenFX/ProximityAudio/Resources/ProximityAudioFxSettings.asset";

    /// <summary>Resources 에셋을 불러온다. 에디터에서 없으면 기본값 에셋을 만들어 둔다.</summary>
    public static ProximityAudioFxSettings Load()
    {
        var s = Resources.Load<ProximityAudioFxSettings>(ResourceName);
        if (s != null) return s;
        s = CreateInstance<ProximityAudioFxSettings>();
#if UNITY_EDITOR
        UnityEditor.AssetDatabase.CreateAsset(s, AssetPath);
        UnityEditor.AssetDatabase.SaveAssets();
#endif
        return s;
    }
}
