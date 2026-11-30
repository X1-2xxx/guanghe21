#if UNITY_EDITOR
using System.IO;
using System.Linq;
using GameSaving;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>只在编辑器中生成一次预制体。运行时完全读取美术可编辑的对象，不动态搭建界面。</summary>
public static class SaveGameUIBuilder
{
    private const string Folder = "Assets/Resources/UI/";
    private static readonly Color Ink = new Color(.25f, .11f, .08f);
    private static Sprite artwork, option, portrait;
    private static Font font;

    [MenuItem("游戏工具/存档/创建或修复存档界面（保留已有布局）")]
    public static void Build()
    {
        font = AssetDatabase.LoadAssetAtPath<Font>(UIFontUtility.FontAssetPath);
        artwork = SpriteAt(Folder + "SaveArchiveArtwork.png");
        option = SpriteAt(Folder + "UI/uisc/IMG_1180.png");
        portrait = CreatePortrait();
        string path = Folder + "SaveGamePanel.prefab";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        // 已有完整存档预制体不重建，避免覆盖后续美术调整。
        if (!prefab)
        {
            var root = Rect("SaveGamePanel", null, Vector2.zero, Vector2.zero);
            Stretch(root);
            var canvas = root.AddComponent<Canvas>(); canvas.overrideSorting = true; canvas.sortingOrder = 31000;
            root.AddComponent<GraphicRaycaster>();
            root.AddComponent<Image>().color = new Color(.10f, .05f, .04f, .92f);
            var view = root.AddComponent<SaveGamePanel>();
            var page = Rect("StoryArchive", root.transform, Vector2.zero, new Vector2(1600, 900));
            var pageImage = page.AddComponent<Image>(); pageImage.sprite = artwork; pageImage.preserveAspect = true;
            var heading = Label("Title", page.transform, "故事存档", new Vector2(0, 375), new Vector2(600, 56), 38, TextAnchor.MiddleCenter);
            heading.color = new Color(1f, .94f, .82f);
            var notice = Label("AutomaticNotice", page.transform, "存档 1 自动保存 · 存档 2、3、4 手动保存", new Vector2(0, -294), new Vector2(1000, 42), 25, TextAnchor.MiddleCenter);
            notice.color = heading.color;
            var close = Button("CloseButton", page.transform, "返回", new Vector2(680, 380), new Vector2(130, 62));
            var cards = new SaveSlotCard[4];
            for (int i = 0; i < 4; i++) cards[i] = Card(page.transform, i, new Vector2(i % 2 == 0 ? -300 : 240, i < 2 ? 180 : -105));
            var status = Label("Status", page.transform, "", new Vector2(0, -340), new Vector2(1100, 42), 24, TextAnchor.MiddleCenter);
            status.color = heading.color;
            var confirmation = Rect("Confirmation", root.transform, Vector2.zero, Vector2.zero); Stretch(confirmation);
            confirmation.AddComponent<Image>().color = new Color(.12f, .06f, .04f, .88f);
            var box = Rect("ConfirmationPaper", confirmation.transform, Vector2.zero, new Vector2(960, 440));
            box.AddComponent<Image>().color = new Color(1f, .94f, .82f);
            var message = Label("Message", box.transform, "是否继续？", new Vector2(0, 55), new Vector2(780, 165), 38, TextAnchor.MiddleCenter);
            var cancel = Button("CancelButton", box.transform, "取消", new Vector2(-215, -115), new Vector2(300, 78));
            var confirm = Button("ConfirmButton", box.transform, "确认", new Vector2(215, -115), new Vector2(300, 78));
            confirmation.SetActive(false);
            var serialized = new SerializedObject(view);
            Set(serialized, "closeButton", close); Set(serialized, "status", status);
            Set(serialized, "confirmation", confirmation); Set(serialized, "confirmationText", message);
            Set(serialized, "confirmButton", confirm); Set(serialized, "cancelButton", cancel);
            var slots = serialized.FindProperty("cards"); slots.arraySize = 4;
            for (int i = 0; i < 4; i++) slots.GetArrayElementAtIndex(i).objectReferenceValue = cards[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(false);
            prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }
        AddEntry(Folder + "MainMenu.prefab", prefab, false);
        AddEntry(Folder + "PausePanel.prefab", prefab, true);
        AssetDatabase.SaveAssets();
        Debug.Log("存档预制体已接入主菜单与暂停菜单：1 自动 + 3 手动，按钮事件已绑定。");
    }

    private static void AddEntry(string path, GameObject prefab, bool allowSaving)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var host = root.GetComponent<SaveGameMenuEntry>();
            if (host) return;
            var entry = Button("StorySaveButton", root.transform, "存档", new Vector2(-220, -125), new Vector2(250, 80));
            var rect = (RectTransform)entry.transform; rect.anchorMin = rect.anchorMax = Vector2.one;
            rect.anchoredPosition = new Vector2(-220, -125);
            // 入口在基础菜单层，原有音量/操作说明/确认弹窗仍能盖住它。
            var firstModal = root.transform.Cast<Transform>().FirstOrDefault(child => child.name == "ConfirmationPanel" || child.name == "SettingsPanel");
            if (firstModal) entry.transform.SetSiblingIndex(firstModal.GetSiblingIndex());
            var panelObject = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
            panelObject.name = "SaveGamePanel"; panelObject.SetActive(false); Stretch(panelObject);
            host = root.AddComponent<SaveGameMenuEntry>();
            var serialized = new SerializedObject(host);
            Set(serialized, "openButton", entry); Set(serialized, "panel", panelObject.GetComponent<SaveGamePanel>());
            serialized.FindProperty("allowSaving").boolValue = allowSaving;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static SaveSlotCard Card(Transform parent, int index, Vector2 position)
    {
        var root = Rect("SaveCard" + (index + 1), parent, position, new Vector2(450, 280));
        var card = root.AddComponent<SaveSlotCard>();
        var icon = Rect("HeroPortrait", root.transform, new Vector2(-142, 90), new Vector2(48, 48)).AddComponent<Image>();
        icon.sprite = portrait; icon.preserveAspect = true; icon.raycastTarget = false;
        // 用户提供的整张美术底图已经写有“存档1—4”；保留可编辑标题引用，避免再画一遍。
        // 以后换成不含文字的底图，只需在 Inspector 勾选这个 Text 组件。
        var title = Label("SlotTitle", root.transform, "存档 " + (index + 1), new Vector2(-10, 10), new Vector2(340, 110), 76, TextAnchor.MiddleCenter);
        title.enabled = false;
        var details = Label("Details", root.transform, "--:--:-- · 尚未开始", new Vector2(-20, -68), new Vector2(260, 38), 24, TextAnchor.MiddleCenter);
        details.resizeTextForBestFit = true; details.resizeTextMinSize = 20; details.resizeTextMaxSize = 24;
        var kind = Label("SlotType", root.transform, index == 0 ? "自动存档" : "手动存档", new Vector2(20, 90), new Vector2(240, 36), 23, TextAnchor.MiddleCenter);
        var save = index == 0 ? null : Button("SaveButton", root.transform, "保存", new Vector2(-75, -120), new Vector2(132, 40));
        if (index == 0) Label("AutomaticOnly", root.transform, "系统保存", new Vector2(-75, -120), new Vector2(132, 40), 23, TextAnchor.MiddleCenter);
        var load = Button("LoadButton", root.transform, "读取", new Vector2(75, -120), new Vector2(132, 40));
        var serialized = new SerializedObject(card);
        serialized.FindProperty("slot").intValue = index;
        serialized.FindProperty("emptyTitle").stringValue = "存档 " + (index + 1);
        Set(serialized, "title", title); Set(serialized, "details", details); Set(serialized, "slotType", kind);
        Set(serialized, "portrait", icon); Set(serialized, "saveButton", save); Set(serialized, "loadButton", load);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return card;
    }
    private static void Set(SerializedObject item, string field, Object value) => item.FindProperty(field).objectReferenceValue = value;
    private static Sprite SpriteAt(string path) => AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
    private static Sprite CreatePortrait()
    {
        // 直接复用正式头像，避免从全身立绘裁切导致脸部不完整。
        return SpriteAt(Folder + "UI/ksui/头.png");
    }
    private static GameObject Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var item = new GameObject(name, typeof(RectTransform));
        item.transform.SetParent(parent, false); var rect = (RectTransform)item.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f); rect.sizeDelta = size; rect.anchoredPosition = position;
        return item;
    }
    private static void Stretch(GameObject item)
    {
        var rect = (RectTransform)item.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero; rect.localScale = Vector3.one;
    }
    private static Text Label(string name, Transform parent, string line, Vector2 position, Vector2 size, int fontSize, TextAnchor anchor)
    {
        var item = Rect(name, parent, position, size); var text = item.AddComponent<Text>();
        text.text = line; text.font = font; text.fontSize = fontSize; text.alignment = anchor; text.color = Ink;
        text.raycastTarget = false; text.supportRichText = false; text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate; text.lineSpacing = 1.2f;
        return text;
    }
    private static Button Button(string name, Transform parent, string line, Vector2 position, Vector2 size)
    {
        var item = Rect(name, parent, position, size); var image = item.AddComponent<Image>();
        image.sprite = option; image.type = Image.Type.Sliced;
        if (!option) image.color = new Color(.90f, .77f, .58f);
        var button = item.AddComponent<Button>(); button.targetGraphic = image;
        var text = Label("Label", item.transform, line, Vector2.zero, size - new Vector2(20, 8), Mathf.Min(32, Mathf.RoundToInt(size.y * .55f)), TextAnchor.MiddleCenter);
        return button;
    }
}
#endif
