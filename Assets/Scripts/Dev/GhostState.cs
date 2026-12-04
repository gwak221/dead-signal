/// <summary>
/// 촬영용 유령 모드(F8) 상태. 게임 코드(몬스터 감지/포획/컷씬 트리거)가 읽는다.
/// 켜고 끄는 코드는 DevShortcuts 에만 있고, 일반 배포(Release) 빌드에서는 항상 false 다.
/// </summary>
public static class GhostState
{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public static bool Active { get; set; }

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Active = false;
#else
    public static bool Active => false;
#endif
}
