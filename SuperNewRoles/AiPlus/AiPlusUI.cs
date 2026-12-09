using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace SuperNewRoles.AiPlus;

[HarmonyPatch(typeof(HudManager), nameof(HudManager.Start))]
public static class AiPlusHudStartPatch
{
    public static void Postfix(HudManager __instance)
    {
        try { AiPlusUI.Create(__instance); }
        catch (Exception e) { Logger.Error("[AI+] ボタンを作れませんでした: " + e); }
    }
}

[HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
public static class AiPlusHudUpdatePatch
{
    public static void Postfix()
    {
        AiPlusMcp.RunPending();
        AiPlusUI.Update();
    }
}

/// <summary>
/// ロビー右上の「AI」ボタンと、その設定パネル。
/// 部屋主・開始前の画面だけで出す。
/// </summary>
public static class AiPlusUI
{
    public static bool Enabled { get; private set; }
    public static string LastAiMessage = "";
    private static readonly List<string> logs = new();

    private static GameObject button;
    private static SpriteRenderer buttonRenderer;
    private static GameObject panel;
    private static TextMeshPro bodyText;
    private static TextMeshPro toggleLabel;
    private static float nextRefresh;
    private static string toast = "";
    private static float toastUntil;

    private static Sprite buttonSprite, panelSprite, smallButtonSprite;

    public static bool InLobby
    {
        get
        {
            try
            {
                return LobbyBehaviour.Instance != null && AmongUsClient.Instance != null
                    && AmongUsClient.Instance.GameState == InnerNet.InnerNetClient.GameStates.Joined;
            }
            catch { return false; }
        }
    }

    public static void AddLog(string text)
    {
        logs.Add($"{DateTime.Now:HH:mm} {text}");
        while (logs.Count > 4) logs.RemoveAt(0);
        nextRefresh = 0f;
    }

    // ───────── 作る ─────────

    public static void Create(HudManager hud)
    {
        buttonSprite ??= MakeButtonSprite();
        panelSprite ??= MakeRoundedSprite(600, 380, 22, new Color32(110, 113, 117, 255), new Color32(24, 26, 28, 245), 6, 100f);
        smallButtonSprite ??= MakeRoundedSprite(150, 46, 12, new Color32(140, 143, 147, 255), new Color32(70, 73, 77, 255), 3, 100f);

        // AI ボタン（右上の、チャット・設定ボタンの左どなり）
        button = new GameObject("AiPlusButton");
        button.layer = hud.gameObject.layer;
        button.transform.SetParent(hud.transform, false);
        buttonRenderer = button.AddComponent<SpriteRenderer>();
        buttonRenderer.sprite = buttonSprite;
        var aspect = button.AddComponent<AspectPosition>();
        aspect.Alignment = AspectPosition.EdgeAlignments.RightTop;
        aspect.DistanceFromEdge = new Vector3(5.48f, 0.48f, -25f);
        aspect.OnEnable();

        var label = MakeText(button.transform, "AI", 3.4f, new Color32(30, 30, 30, 255), new Vector3(0f, 0.01f, -0.1f), new Vector2(1f, 1f), TextAlignmentOptions.Center);
        label.fontStyle = FontStyles.Bold;

        var collider = button.AddComponent<BoxCollider2D>();
        collider.size = new Vector2(0.85f, 0.85f);
        SetupButton(button, collider, TogglePanel, buttonRenderer);
        button.SetActive(false);

        // パネル（画面の真ん中）
        panel = new GameObject("AiPlusPanel");
        panel.layer = hud.gameObject.layer;
        panel.transform.SetParent(hud.transform, false);
        panel.transform.localPosition = new Vector3(0f, 0.25f, -60f);
        var bg = panel.AddComponent<SpriteRenderer>();
        bg.sprite = panelSprite;
        // パネルの後ろをクリックしても下の物が反応しないようにする
        var panelCollider = panel.AddComponent<BoxCollider2D>();
        panelCollider.size = new Vector2(6f, 3.8f);

        bodyText = MakeText(panel.transform, "", 1.45f, Color.white, new Vector3(0f, 0.3f, -0.1f), new Vector2(5.5f, 2.9f), TextAlignmentOptions.TopLeft);
        bodyText.enableWordWrapping = true;
        bodyText.richText = true;

        float y = -1.45f;
        toggleLabel = MakeSmallButton(panel.transform, "オンにする", new Vector3(-2.1f, y, -0.1f), ToggleServer);
        MakeSmallButton(panel.transform, "URL をコピー", new Vector3(-0.7f, y, -0.1f), CopyUrl);
        MakeSmallButton(panel.transform, "元に戻す", new Vector3(0.7f, y, -0.1f), UndoFromPanel);
        MakeSmallButton(panel.transform, "閉じる", new Vector3(2.1f, y, -0.1f), () => panel.SetActive(false));
        panel.SetActive(false);
    }

    private static TextMeshPro MakeSmallButton(Transform parent, string text, Vector3 pos, Action onClick)
    {
        var go = new GameObject("AiPlusPanelButton");
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = smallButtonSprite;
        var tmp = MakeText(go.transform, text, 1.4f, Color.white, new Vector3(0f, 0f, -0.1f), new Vector2(1.5f, 0.46f), TextAlignmentOptions.Center);
        var col = go.AddComponent<BoxCollider2D>();
        col.size = new Vector2(1.5f, 0.46f);
        SetupButton(go, col, onClick, sr);
        return tmp;
    }

    private static void SetupButton(GameObject go, BoxCollider2D collider, Action onClick, SpriteRenderer hoverTarget)
    {
        var pb = go.AddComponent<PassiveButton>();
        pb.Colliders = new Collider2D[] { collider };
        pb.OnClick = new();
        pb.OnMouseOver = new();
        pb.OnMouseOut = new();
        pb.OnClick.AddListener((UnityAction)(() => onClick()));
        pb.OnMouseOver.AddListener((UnityAction)(() => { if (go == button) buttonHovered = true; if (hoverTarget != null) hoverTarget.color = new Color(0.8f, 1f, 0.85f); }));
        pb.OnMouseOut.AddListener((UnityAction)(() => { if (go == button) buttonHovered = false; if (hoverTarget != null) hoverTarget.color = Color.white; }));
    }

    private static TextMeshPro MakeText(Transform parent, string text, float size, Color color, Vector3 pos, Vector2 box, TextAlignmentOptions align)
    {
        var go = new GameObject("Text");
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        var tmp = go.AddComponent<TextMeshPro>();
        // 日本語が出るように、ゲームのタスク欄と同じフォントを使う
        var template = HudManager.Instance?.TaskPanel?.taskText;
        if (template != null)
        {
            tmp.font = template.font;
            tmp.fontSharedMaterial = template.fontSharedMaterial;
        }
        tmp.text = text;
        tmp.fontSize = size;
        tmp.color = color;
        tmp.alignment = align;
        tmp.enableWordWrapping = false;
        tmp.rectTransform.sizeDelta = box;
        return tmp;
    }

    // ───────── 毎フレーム ─────────

    public static void Update()
    {
        if (button == null) return;
        bool show = InLobby && AmongUsClient.Instance.AmHost;
        if (button.activeSelf != show) button.SetActive(show);
        if (!show)
        {
            if (panel != null && panel.activeSelf) panel.SetActive(false);
            return;
        }
        // ボタンの色で状態を見せる（オン＝緑がかる）
        if (buttonRenderer != null && !IsHovered())
            buttonRenderer.color = Enabled ? new Color(0.75f, 1f, 0.8f) : Color.white;

        if (panel != null && panel.activeSelf && Time.time >= nextRefresh)
        {
            nextRefresh = Time.time + 0.5f;
            RefreshPanel();
        }
    }

    private static bool buttonHovered;
    private static bool IsHovered() => buttonHovered;

    private static void RefreshPanel()
    {
        string state = Enabled
            ? (AiPlusMcp.Running ? "<color=#6f6>オン</color>" : "<color=#f66>オン（サーバーを開けませんでした）</color>")
            : "<color=#aaa>オフ</color>";
        string last = AiPlusMcp.LastRequestUtc == DateTime.MinValue
            ? "まだ"
            : $"{(int)(DateTime.UtcNow - AiPlusMcp.LastRequestUtc).TotalSeconds} 秒前" + (AiPlusMcp.ClientName != "" ? $"（{AiPlusMcp.ClientName}）" : "");
        string msg = string.IsNullOrEmpty(LastAiMessage) ? "<color=#888>（まだありません）</color>" : Escape(LastAiMessage.Length > 160 ? LastAiMessage[..160] + "…" : LastAiMessage);
        string log = logs.Count == 0 ? "<color=#888>（まだありません）</color>" : string.Join("\n", logs);

        string text =
            "<b><size=130%>AI 編成アシスト</size></b>\n" +
            "<size=85%><color=#ccc>自分の AI を MCP でつなぐと、役職の編成や設定をおすすめに変えてもらえます。部屋主・開始前の画面だけで使えます。</color></size>\n" +
            $"状態: {state}" + (Enabled && AiPlusMcp.Running ? $"   接続先: <color=#8cf>{AiPlusMcp.Url}</color>" : "") + "\n" +
            $"AI との最後の通信: {last}\n" +
            $"<b>AI のひとこと</b>\n<size=90%>{msg}</size>\n" +
            $"<b>変更の記録</b>" + (AiPlusUndo.HasSnapshot ? " <size=80%><color=#fc6>（「元に戻す」で取り消せます）</color></size>" : "") + $"\n<size=85%>{log}</size>";
        if (Time.time < toastUntil) text += $"\n<color=#ff8>{toast}</color>";
        bodyText.text = text;
        toggleLabel.text = Enabled ? "オフにする" : "オンにする";
    }

    private static string Escape(string s) => s.Replace("<", "＜").Replace(">", "＞");

    // ───────── ボタンの動き ─────────

    private static void TogglePanel()
    {
        if (!InLobby || !AmongUsClient.Instance.AmHost) return;
        panel.SetActive(!panel.activeSelf);
        nextRefresh = 0f;
    }

    private static void ToggleServer()
    {
        Enabled = !Enabled;
        if (Enabled)
        {
            AiPlusMcp.Start();
            if (AiPlusMcp.Running)
            {
                GUIUtility.systemCopyBuffer = AiPlusMcp.Url;
                Toast("接続先をコピーしました。AI に「Among Us の設定をおすすめにして」と頼んでください");
            }
            else Toast("サーバーを開けませんでした: " + AiPlusMcp.LastError);
        }
        else
        {
            AiPlusMcp.Stop();
            Toast("オフにしました");
        }
        nextRefresh = 0f;
    }

    private static void CopyUrl()
    {
        if (!AiPlusMcp.Running) { Toast("先に「オンにする」を押してください"); return; }
        GUIUtility.systemCopyBuffer = AiPlusMcp.Url;
        Toast("接続先をコピーしました");
    }

    private static void UndoFromPanel()
    {
        if (!AiPlusUndo.HasSnapshot) { Toast("戻すものはありません"); return; }
        Toast(AiPlusUndo.Restore());
    }

    private static void Toast(string text)
    {
        toast = text;
        toastUntil = Time.time + 6f;
        nextRefresh = 0f;
    }

    // ───────── 絵を作る ─────────

    /// <summary>本来のボタンに合わせた、灰色のふち＋明るい四角の「AI」ボタン</summary>
    private static Sprite MakeButtonSprite()
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var outer = new Color32(92, 96, 100, 255);
        var ring = new Color32(20, 20, 20, 255);
        var inner = new Color32(184, 186, 190, 255);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Color32 c = new(0, 0, 0, 0);
                if (InRounded(x, y, size, size, 0, 26)) c = outer;
                if (InRounded(x, y, size, size, 10, 18)) c = ring;
                if (InRounded(x, y, size, size, 18, 8)) c = inner;
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 150f);
    }

    private static Sprite MakeRoundedSprite(int w, int h, int radius, Color32 border, Color32 fill, int borderWidth, float ppu)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                Color32 c = new(0, 0, 0, 0);
                if (InRounded(x, y, w, h, 0, radius)) c = border;
                if (InRounded(x, y, w, h, borderWidth, Math.Max(1, radius - borderWidth))) c = fill;
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), ppu);
    }

    /// <summary>(x,y) が、外から inset だけ内側の、角の丸い四角の中にあるか</summary>
    private static bool InRounded(int x, int y, int w, int h, int inset, int r)
    {
        int left = inset, right = w - 1 - inset, bottom = inset, top = h - 1 - inset;
        if (x < left || x > right || y < bottom || y > top) return false;
        int cx = Math.Clamp(x, left + r, right - r);
        int cy = Math.Clamp(y, bottom + r, top - r);
        int dx = x - cx, dy = y - cy;
        return dx * dx + dy * dy <= r * r;
    }
}
