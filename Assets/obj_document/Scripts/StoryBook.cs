using DeadSignal.Audio;
using UnityEngine;

/// <summary>
/// 스토리북(수집 문서). 씬 시작 시 로그북에 잠금 항목으로 등록되고,
/// E 로 상호작용하면 잠금 해제 + 하단 "획득" 알림 + 오브젝트가 사라진다.
/// 본문은 줍는 순간이 아니라 일시정지 메뉴 로그북에서 읽는다.
/// 제목을 비우면 오브젝트 이름이 로그북 항목 이름이 된다 (항목은 오브젝트별로 따로 등록되므로 이름이 같아도 된다).
/// 콜라이더가 자식 포함 하나도 없으면 렌더러 범위에 맞는 BoxCollider 를 자동으로 붙인다.
/// </summary>
[DisallowMultipleComponent]
public class StoryBook : MonoBehaviour, IInteractable
{
    [Tooltip("로그북 항목 이름. 비우면 오브젝트 이름 사용")]
    public string title = "";

    [Tooltip("로그북에서 열람할 본문")]
    [TextArea(4, 15)] public string text = "";

    [Tooltip("하단 안내 문구")]
    public string prompt = "[E] TAKE";

    [Tooltip("획득 시 재생할 사운드 (AudioManager 이름). 비우면 없음")]
    public string pickupSound = "item_docu";

    /// <summary>로그북에 등록되는 이름.</summary>
    public string LogTitle => string.IsNullOrEmpty(title) ? gameObject.name : title;

    void Awake() => DocumentInspect.EnsureCollider(gameObject);

    void Start() => DocumentLogbook.Register(this, LogTitle, text);

    // ───────── IInteractable ─────────
    public string GetInteractionText() =>
        (!isActiveAndEnabled || DocumentInspect.IsInspecting || PosterInspect.IsInspecting) ? string.Empty : prompt;

    public void Interact(PlayerInteraction player)
    {
        if (!isActiveAndEnabled || player == null) return;
        if (DocumentInspect.IsInspecting || PosterInspect.IsInspecting) return;
        if (PlayerHide.IsPlayerHiding || GameMenuManager.MenuOpen) return;

        DocumentLogbook.SetAcquired(this);
        DocumentSubtitleUI.Show(this, LogTitle + " 획득");
        if (!string.IsNullOrEmpty(pickupSound)) AudioManager.Play(pickupSound);
        gameObject.SetActive(false);
    }
}
