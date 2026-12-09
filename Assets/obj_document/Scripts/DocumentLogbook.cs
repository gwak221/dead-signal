using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 런타임 로그북. StoryBook 이 Start 에서 Register 로 항목을 등록하고,
/// 획득 시 SetAcquired 로 잠금이 해제된다. 씬 재로드 시 초기화.
/// </summary>
public static class DocumentLogbook
{
    struct Entry
    {
        public Object owner;   // 등록한 오브젝트 — 이름이 같은 항목도 따로 구분
        public string title;
        public string text;
        public bool   acquired;
    }

    static readonly List<Entry> entries = new List<Entry>();

    static RectTransform listRoot;
    static GameObject    popup;
    static Text          popupTitle;
    static Text          popupBody;
    static Font          osFont;
    static Sprite        white;

    static readonly Color Hot      = new Color(0.94f, 0.91f, 0.84f, 1f);
    static readonly Color Cold     = new Color(0.72f, 0.70f, 0.64f, 1f);
    static readonly Color Locked   = new Color(0.38f, 0.36f, 0.33f, 1f);
    static readonly Color Card     = new Color(0.09f, 0.085f, 0.078f, 0.98f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        entries.Clear();
        listRoot   = null;
        popup      = null;
        popupTitle = null;
        popupBody  = null;
        osFont     = null;
    }

    public static bool IsPopupOpen => popup != null && popup.activeSelf;

    // ───────── 등록 / 획득 ─────────

    /// <summary>StoryBook.Start 에서 호출 — 잠금 상태로 목록에 추가.</summary>
    public static void Register(Object owner, string title, string text)
    {
        if (owner == null) return;
        // 씬 재로드로 파괴된 이전 오브젝트의 항목 제거 (재시작 시 처음 상태로)
        entries.RemoveAll(e => e.owner == null);
        // 중복 등록 방지
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].owner == owner) return;

        entries.Add(new Entry { owner = owner, title = title, text = text, acquired = false });
        RefreshList();
    }

    /// <summary>StoryBook.Interact 에서 호출 — 해당 항목 잠금 해제.</summary>
    public static void SetAcquired(Object owner)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].owner != owner) continue;
            var e = entries[i];
            e.acquired = true;
            entries[i] = e;
            RefreshList();
            return;
        }
    }

    // ───────── UI 구성 ─────────

    public static void Build(RectTransform entriesRoot, Transform popupParent)
    {
        EnsureFont();
        listRoot = BuildScroll(entriesRoot);
        BuildPopup(popupParent);
        RefreshList();
    }

    /// <summary>항목이 많아도 패널 밖으로 넘치지 않게 마우스 휠 스크롤 목록을 만든다. 행이 들어갈 content 를 반환.</summary>
    static RectTransform BuildScroll(RectTransform area)
    {
        var viewGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
        viewGo.transform.SetParent(area, false);
        var view = (RectTransform)viewGo.transform;
        view.anchorMin = Vector2.zero;
        view.anchorMax = Vector2.one;
        view.offsetMin = view.offsetMax = Vector2.zero;
        var viewImg = viewGo.GetComponent<Image>();   // 빈 곳에서도 휠이 먹도록 투명 레이캐스트 영역
        viewImg.sprite = WhiteSprite();
        viewImg.color  = new Color(1f, 1f, 1f, 0f);

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(view, false);
        var content = (RectTransform)contentGo.transform;
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot     = new Vector2(0f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;

        var scroll = area.gameObject.AddComponent<ScrollRect>();
        scroll.viewport          = view;
        scroll.content           = content;
        scroll.horizontal        = false;
        scroll.vertical          = true;
        scroll.movementType      = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30f;
        scroll.inertia           = false;
        return content;
    }

    static void BuildPopup(Transform parent)
    {
        var root = new GameObject("DocPopup", typeof(RectTransform), typeof(Image), typeof(Button));
        root.transform.SetParent(parent, false);
        var rt = (RectTransform)root.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var dim = root.GetComponent<Image>();
        dim.sprite = WhiteSprite();
        dim.color  = new Color(0f, 0f, 0f, 0.45f);
        dim.raycastTarget = true;
        var closeBtn = root.GetComponent<Button>();
        closeBtn.targetGraphic = dim;
        closeBtn.transition    = Selectable.Transition.None;
        closeBtn.navigation    = new Navigation { mode = Navigation.Mode.None };
        closeBtn.onClick.AddListener(() => ClosePopup());
        popup = root;

        var cardGo = new GameObject("Card", typeof(RectTransform), typeof(Image));
        cardGo.transform.SetParent(root.transform, false);
        var card = (RectTransform)cardGo.transform;
        card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
        card.pivot     = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(740f, 440f);
        card.anchoredPosition = new Vector2(-150f, -8f);
        var cardImg = cardGo.GetComponent<Image>();
        cardImg.sprite = HudRoughSprite.Get(740, 440);
        cardImg.type   = Image.Type.Simple;
        cardImg.color  = Card;
        cardImg.raycastTarget = true;

        popupTitle = MakeText(card, "Title", 28, Hot,
            new Vector2(32f, -28f), new Vector2(676f, 36f), TextAnchor.UpperLeft);
        popupBody = MakeText(card, "Body", 20, new Color(0.86f, 0.83f, 0.76f, 1f),
            new Vector2(32f, -80f), new Vector2(676f, 320f), TextAnchor.UpperLeft);

        root.SetActive(false);
    }

    static void RefreshList()
    {
        if (listRoot == null) return;

        for (int i = listRoot.childCount - 1; i >= 0; i--)
            Object.Destroy(listRoot.GetChild(i).gameObject);

        for (int i = 0; i < entries.Count; i++)
            MakeRow(listRoot, i);

        listRoot.sizeDelta = new Vector2(0f, entries.Count * 60f);   // 스크롤 범위
    }

    static void Open(int index)
    {
        if (popup == null || index < 0 || index >= entries.Count) return;
        if (!entries[index].acquired) return;   // 잠금 상태면 열람 불가

        popupTitle.text = entries[index].title;
        popupBody.text  = entries[index].text;
        Request(entries[index].title + entries[index].text);
        popup.SetActive(true);
        popup.transform.SetAsLastSibling();
    }

    public static bool ClosePopup()
    {
        if (!IsPopupOpen) return false;
        popup.SetActive(false);
        return true;
    }

    // ───────── 행 생성 ─────────

    static void MakeRow(RectTransform parent, int index)
    {
        bool acq = entries[index].acquired;

        var go = new GameObject("Doc_" + index, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot     = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(600f, 56f);
        rt.anchoredPosition = new Vector2(0f, -index * 60f);

        var hit = go.GetComponent<Image>();
        hit.sprite = WhiteSprite();
        hit.color  = new Color(1f, 1f, 1f, 0f);
        hit.raycastTarget = acq;   // 미획득이면 클릭 불가
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = hit;
        btn.transition    = Selectable.Transition.None;
        btn.navigation    = new Navigation { mode = Navigation.Mode.None };
        int captured = index;
        if (acq) btn.onClick.AddListener(() => Open(captured));

        // 제목 텍스트
        var label = MakeText(rt, "Name", 22, acq ? Cold : Locked,
            new Vector2(8f, -8f), new Vector2(530f, 40f), TextAnchor.UpperLeft);
        label.text = entries[index].title;
        Request(entries[index].title);

        // 잠금 / 획득 표시
        var badge = MakeText(rt, "Badge", 18, acq ? new Color(0.56f, 0.72f, 0.56f, 1f) : Locked,
            new Vector2(-8f, -8f), new Vector2(60f, 40f), TextAnchor.UpperRight);
        badge.rectTransform.anchorMin = badge.rectTransform.anchorMax = new Vector2(1f, 1f);
        badge.rectTransform.pivot     = new Vector2(1f, 1f);
        badge.text = acq ? "READ" : "---";

        if (acq) go.AddComponent<LogbookRowHover>().label = label;
    }

    // ───────── 헬퍼 ─────────

    static Text MakeText(Transform parent, string name, int size, Color color,
        Vector2 pos, Vector2 sizeDelta, TextAnchor align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<Text>();
        t.font = osFont != null ? osFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize   = size;
        t.color      = color;
        t.alignment  = align;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow   = VerticalWrapMode.Overflow;
        t.supportRichText    = false;
        t.raycastTarget      = false;
        t.lineSpacing        = 1.1f;
        var rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot     = new Vector2(0f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta        = sizeDelta;
        return t;
    }

    static void EnsureFont()
    {
        if (osFont != null) return;
        osFont = Font.CreateDynamicFontFromOSFont(
            new[] { "Malgun Gothic", "맑은 고딕", "Gulim", "굴림" }, 64);
    }

    static void Request(string value)
    {
        if (osFont == null || string.IsNullOrEmpty(value)) return;
        int[] sizes = { 18, 20, 22, 28 };
        foreach (int s in sizes)
        {
            osFont.RequestCharactersInTexture(value, s, FontStyle.Normal);
            osFont.RequestCharactersInTexture(value, s, FontStyle.Italic);
        }
    }

    static Sprite WhiteSprite()
    {
        if (white != null) return white;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            { hideFlags = HideFlags.HideAndDontSave };
        tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply(false);
        white = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
        white.hideFlags = HideFlags.HideAndDontSave;
        return white;
    }
}

/// <summary>로그북 행 마우스 오버 하이라이트 (획득된 항목에만 붙음).</summary>
public class LogbookRowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Text label;
    bool  over;
    float hot;

    static readonly Color Hot  = new Color(0.94f, 0.91f, 0.84f, 1f);
    static readonly Color Cold = new Color(0.72f, 0.70f, 0.64f, 1f);

    public void OnPointerEnter(PointerEventData e) => over = true;
    public void OnPointerExit(PointerEventData e)  => over = false;

    void Update()
    {
        float k = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime);
        hot = Mathf.Lerp(hot, over ? 1f : 0f, k);
        if (label != null) label.color = Color.Lerp(Cold, Hot, hot);
    }
}
