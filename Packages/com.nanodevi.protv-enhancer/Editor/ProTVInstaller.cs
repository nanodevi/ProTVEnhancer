using System;
using System.Linq;
using ArchiTech.ProTV;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace Nanodevi.ProTVEnhancer.Editor
{
    [InitializeOnLoad]
    public static class ProTVInstaller
    {
        const string Action = "安装 ProTV 增强";
        const string QueueName = "ProTV Enhancer Queue";
        const string RecoveryName = "ProTV Enhancer Recovery";

        [MenuItem("Tools/幻梦幻不梦蝶/ProTV 增强/检查并安装控制台", false, 2)]
        public static void InstallSelected() => InstallSelection(false);

        [MenuItem("Tools/幻梦幻不梦蝶/ProTV 增强/一键安装控制台与 SleepMusic", false, 1)]
        public static void InstallWithSleepMusic() => InstallSelection(true);

        static bool installing;

        static ProTVInstaller()
        {
            // SleepMusic 1.2.0 has no notification. Keep its manual install path working on upgrade.
            typeof(SleepMusicConfigUtility).GetEvent("PlayerSynced")?.AddEventHandler(null,
                (System.Action<SleepMusicLyricsController>)OnPlayerSynced);
        }

        static void OnPlayerSynced(SleepMusicLyricsController stage)
        {
            if (installing || !stage || !stage.stageOnlyMode || !stage.rawUdonPlayer ||
                EditorApplication.isPlayingOrWillChangePlaymode || EditorUtility.IsPersistent(stage)) return;
            var tv = stage.rawUdonPlayer.GetComponent<TVManager>();
            if (!tv || tv.gameObject.scene != stage.gameObject.scene ||
                UdonSharpEditorUtility.GetBackingUdonBehaviour(tv) != stage.rawUdonPlayer) return;
            var node = tv.transform.Find(QueueName);
            var queue = node ? node.GetComponent<MoonNookQueue>() : null;
            if (!queue || queue.tv != tv) return; // Never install on an unrelated or custom console.
            if (queue.stage && queue.stage != stage)
            {
                Debug.LogWarning("该 ProTV 已连接另一座舞台，请检查绑定。", stage);
                return;
            }
            if (!queue.stage || !queue.driveStage || !stage.coordinateDownloads || !queue.danmakuLabel)
            {
                try { Install(tv); }
                catch (InvalidOperationException ex) { Debug.LogError(ex.Message, tv); }
                return;
            }
            if (queue.prefix?.Get() != stage.fixedInputPrefix?.Get())
            {
                Undo.RecordObject(queue, Action);
                queue.prefix = stage.fixedInputPrefix;
                Sync(queue);
            }
        }

        static void InstallSelection(bool includeStage)
        {
            var selected = Selection.activeGameObject;
            var tv = selected ? selected.GetComponentInParent<TVManager>(true) : null;
            if (!tv && selected)
            {
                var managers = selected.GetComponentsInChildren<TVManager>(true);
                if (managers.Length == 1) tv = managers[0];
            }
            if (!tv || !tv.gameObject.scene.IsValid() || EditorUtility.IsPersistent(tv))
            {
                EditorUtility.DisplayDialog("ProTV 增强", "请在场景层级中选中一台 ProTV 或它的子物体。", "确定");
                return;
            }
            try
            {
                var panel = Install(tv, includeStage);
                if (includeStage)
                {
                    Selection.activeGameObject = panel.GetComponent<MoonNookQueue>().stage.gameObject;
                    SleepMusicSettingsWindow.OpenWindow();
                }
                Debug.Log($"已检查 {tv.name} 的播放队列、标题栏与播放恢复插件。", tv);
            }
            catch (InvalidOperationException ex)
            {
                EditorUtility.DisplayDialog("ProTV 增强", ex.Message, "确定");
            }
        }

        public static Canvas Install(TVManager tv) => Install(tv, false);

        public static Canvas Install(TVManager tv, bool includeStage)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || !tv || !tv.gameObject.scene.IsValid() ||
                EditorUtility.IsPersistent(tv) || UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("请在非运行状态选择场景中的 ProTV 实例。");

            var controls = tv.GetComponentsInChildren<MediaControls>(true);
            var player = UdonSharpEditorUtility.GetBackingUdonBehaviour(tv);
            var stages = Resources.FindObjectsOfTypeAll<SleepMusicLyricsController>()
                .Where(s => s.gameObject.scene == tv.gameObject.scene &&
                    (s.transform.IsChildOf(tv.transform) || (player && s.rawUdonPlayer == player) || s.playerController == tv))
                .ToArray();
            if (controls.Length != 1 || controls[0].tv != tv || controls[0].queue || stages.Length > 1)
                throw new InvalidOperationException("需要一个已绑定的 MediaControls、至多一个纯歌词舞台，且不能已有其他播放队列。");
            var ui = controls[0];
            var stage = stages.FirstOrDefault();
            if (stage && (!stage.stageOnlyMode || (stage.rawUdonPlayer && stage.rawUdonPlayer != player) ||
                (stage.playerController && stage.playerController != tv)))
                throw new InvalidOperationException("需要一座未绑定或已绑定至当前播放器的纯歌词舞台。");
            var installed = Resources.FindObjectsOfTypeAll<MoonNookQueue>()
                .Where(q => q.gameObject.scene == tv.gameObject.scene && q.tv == tv).ToArray();
            if (installed.Any(q => q.transform != tv.transform.Find(QueueName) || (q.stage && q.stage != stage)))
                throw new InvalidOperationException("此播放器已有专用队列或舞台，已保留原有安装。");
            var bar = ui.transform as RectTransform;
            if (!bar || bar.rect.width <= 0 || !ui.GetComponent<Canvas>())
                throw new InvalidOperationException("无法定位播放器控制栏。");
            var so = new SerializedObject(ui);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var input = Required(so, "mainUrlInput").objectReferenceValue as VRCUrlInputField;
            var volume = Required(so, "volume").objectReferenceValue as Slider;
            if (!input || !volume) throw new InvalidOperationException("缺少主输入框或音量条。");
            var timeout = Required(new SerializedObject(tv), "maxAllowedLoadingTime").floatValue;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Action);
            installing = true;
            try
            {
                if (!stage && includeStage)
                {
                    const string path = "Packages/com.nanodevi.sleep-music-player/Prefabs/SleepMusicStage (Lyrics & Cover Only).prefab";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (!prefab) throw new InvalidOperationException("未找到 SleepMusic 纯歌词舞台预制件。");
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, tv.transform);
                    Undo.RegisterCreatedObjectUndo(instance, Action);
                    stage = instance.GetComponent<SleepMusicLyricsController>();
                    if (!stage) throw new InvalidOperationException("舞台预制件缺少 SleepMusic 控制器。");
                }
                if (stage)
                {
                    if (!stage.rawUdonPlayer || stage.videoPlayers == null || stage.videoPlayers.Length == 0 ||
                        stage.videoPlayers.Any(v => !v || !v.transform.IsChildOf(tv.transform)))
                        SleepMusicConfigUtility.BindFromTargetObject(stage, tv.gameObject);
                    if (!stage.danmakuOverlay || VRC.SDKBase.VRCUrl.IsNullOrEmpty(stage.fixedInputPrefix))
                        throw new InvalidOperationException("请先配置纯舞台的弹幕与链接前缀。");
                    using var stageData = new SerializedObject(stage);
                    var lines = stageData.FindProperty("translationLineTexts");
                    if (lines != null && (lines.arraySize != 5 || Enumerable.Range(0,5)
                        .Any(i => !lines.GetArrayElementAtIndex(i).objectReferenceValue)))
                    {
                        SleepMusicConfigUtility.EnsureCurvedAssetsAndLayout(stage);
                    }
                    so.Update();
                }
                var info = BindTitle(so, font);
                if (stage) Required(so, "mainUrlDefault.url").stringValue = stage.fixedInputPrefix.Get();
                if (so.ApplyModifiedProperties()) Sync(ui);
                var origin = tv.transform.InverseTransformPoint(bar.TransformPoint(
                    new Vector3(bar.rect.center.x, bar.rect.yMin - bar.rect.width * .077f, 0)));
                float width = tv.transform.InverseTransformVector(bar.TransformVector(Vector3.right * bar.rect.width)).magnitude;
                var panel = QueuePanel.Install(tv.transform, tv, ui, stage, info, QueueName, origin,
                    Quaternion.Inverse(tv.transform.rotation) * bar.rotation, width / 1760f);
                var queue = panel.GetComponent<MoonNookQueue>();
                if (stage)
                {
                    var slider = (RectTransform)volume.transform;
                    var row = (RectTransform)slider.parent;
                    var target = UdonSharpEditorUtility.GetBackingUdonBehaviour(queue);
                    if (!row.Find("Danmaku"))
                    {
                        if (slider.rect.width < 102 || slider.pivot.x != 1 || slider.anchorMax.x != 1)
                            throw new InvalidOperationException("音量条布局与默认 V2 控制栏不兼容。");
                        Undo.RecordObject(slider, Action);
                        slider.sizeDelta -= new Vector2(42, 0);
                        slider.anchoredPosition -= new Vector2(42, 0);
                        Record(slider);
                    }
                    var label = ButtonLabel(row, "Danmaku", stage.danmakuOverlay.enableDanmaku ? "弹幕 开" : "弹幕 关",
                        37, 0, target, nameof(MoonNookQueue.ToggleDanmaku));
                    var alt = queue.altInput;
                    var prefix = stage.fixedInputPrefix.Get();
                    if (alt && alt != input && alt.GetUrl()?.Get() == prefix &&
                        string.IsNullOrEmpty(Required(so, "alternateUrlDefault.url").stringValue))
                    {
                        Undo.RecordObject(alt, Action);
                        alt.SetUrl(VRC.SDKBase.VRCUrl.Empty);
                        Record(alt);
                    }
                    if (VRC.SDKBase.VRCUrl.IsNullOrEmpty(input.GetUrl()))
                    {
                        Undo.RecordObject(input, Action);
                        input.SetUrl(stage.fixedInputPrefix);
                        Record(input);
                    }
                    if (stage.urlInputField != input || !stage.coordinateDownloads ||
                        stage.playerSubmitTarget != target || stage.playerSubmitEvent != nameof(MoonNookQueue._Submit))
                    {
                        Undo.RecordObject(stage, Action);
                        stage.urlInputField = input;
                        stage.playerSubmitTarget = target;
                        stage.playerSubmitEvent = nameof(MoonNookQueue._Submit);
                        stage.coordinateDownloads = true;
                    }
                    // A prefab upgrade can populate the proxy while old scene overrides still lack Udon rows.
                    Sync(stage);
                    if (!queue.driveStage || queue.danmakuLabel != label)
                    {
                        Undo.RecordObject(queue, Action);
                        queue.driveStage = true;
                        queue.danmakuLabel = label;
                        Sync(queue);
                    }
                }
                var node = tv.transform.Find(RecoveryName);
                var recovery = node ? node.GetComponent<MoonNookProTV>() : null;
                if (node && (!recovery || recovery.tv != tv))
                    throw new InvalidOperationException("播放恢复节点被其他组件占用。");
                if (!node)
                {
                    var go = new GameObject(RecoveryName);
                    Undo.RegisterCreatedObjectUndo(go, Action);
                    go.transform.SetParent(tv.transform, false);
                    recovery = go.AddUdonSharpComponent<MoonNookProTV>();
                }
                if (recovery.tv != tv || recovery.loadTimeout != timeout || recovery.infoDisplay != info)
                {
                    Undo.RecordObject(recovery, Action);
                    recovery.tv = tv;
                    recovery.loadTimeout = timeout;
                    recovery.infoDisplay = info;
                    Sync(recovery);
                }
                var backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(recovery);
                if (backing.SyncMethod != VRC.SDKBase.Networking.SyncType.None)
                {
                    Undo.RecordObject(backing, Action);
                    backing.SyncMethod = VRC.SDKBase.Networking.SyncType.None;
                    Record(backing);
                }
                Undo.CollapseUndoOperations(group);
                return panel;
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            finally { installing = false; }
        }

        static Text BindTitle(SerializedObject controls, Font font)
        {
            var original = Required(controls, "infoDisplayTMP").objectReferenceValue as TMPro.TextMeshProUGUI;
            var field = Required(controls, "infoDisplay");
            if (!original || !font) throw new InvalidOperationException("找不到 ProTV 标题栏或中文字体。");
            var node = original.transform.Find("ProTVEnhancerTitle");
            var label = node ? node.GetComponent<Text>() : null;
            if ((node && !label) || (field.objectReferenceValue && field.objectReferenceValue != label))
                throw new InvalidOperationException("ProTV 标题栏已有其他绑定。");
            if (!label)
            {
                var go = new GameObject("ProTVEnhancerTitle", typeof(RectTransform), typeof(Text));
                Undo.RegisterCreatedObjectUndo(go, Action);
                go.layer = original.gameObject.layer;
                label = go.GetComponent<Text>();
                var rect = label.rectTransform;
                rect.SetParent(original.transform, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.sizeDelta = Vector2.zero;
                label.font = font;
                label.fontSize = 11;
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 7;
                label.resizeTextMaxSize = 11;
                label.alignment = TextAnchor.MiddleCenter;
                label.color = original.color;
                label.raycastTarget = false;
                label.supportRichText = false;
                label.text = "暂无播放";
            }
            // Use ProTV's native Text output in the same rectangle, including its status and error messages.
            if (original.enabled)
            {
                Undo.RecordObject(original, Action);
                original.enabled = false;
                Record(original);
            }
            field.objectReferenceValue = label;
            // The queue supplies the submitter. ProTV's native prefix identifies the TV owner.
            Required(controls, "showMediaOwner").boolValue = false;
            return label;
        }

        static Text ButtonLabel(RectTransform row, string name, string caption, float width, float offset,
            UdonBehaviour target, string method)
        {
            var t = row.Find(name) as RectTransform;
            if (!t)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
                Undo.RegisterCreatedObjectUndo(go, Action);
                go.layer = row.gameObject.layer;
                t = (RectTransform)go.transform;
                t.SetParent(row, false);
                t.anchorMin = t.anchorMax = t.pivot = Vector2.right;
                t.sizeDelta = new Vector2(width, 20);
                t.anchoredPosition = new Vector2(-offset, 0);
                var image = go.GetComponent<Image>();
                image.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
                image.type = Image.Type.Sliced;
                image.color = new Color(.2f,.2f,.2f,1);
                var b = go.GetComponent<Button>();
                b.targetGraphic = image;
                b.navigation = new Navigation { mode = Navigation.Mode.None };
                var colors = b.colors;
                colors.highlightedColor = new Color(.7f,.7f,.7f,1);
                colors.pressedColor = new Color(.4f,.4f,.4f,1);
                b.colors = colors;
                var label = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                label.gameObject.layer = go.layer;
                label.transform.SetParent(t, false);
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.sizeDelta = Vector2.zero;
                label.raycastTarget = false;
                label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                label.fontSize = 8;
                label.alignment = TextAnchor.MiddleCenter;
                label.text = caption;
            }
            var button = t.GetComponent<Button>();
            var text = t.GetComponentInChildren<Text>(true);
            if (!button || !text || !text.font || !target || button.onClick.GetPersistentEventCount() > 1)
                throw new InvalidOperationException(name + " 控件结构异常。");
            var click = button.onClick;
            if (click.GetPersistentEventCount() == 1)
            {
                string arg = Required(new SerializedObject(button),
                    "m_OnClick.m_PersistentCalls.m_Calls.Array.data[0].m_Arguments.m_StringArgument").stringValue;
                if (click.GetPersistentTarget(0) == target && click.GetPersistentMethodName(0) == nameof(UdonBehaviour.SendCustomEvent)
                    && arg == method && click.GetPersistentListenerState(0) == UnityEventCallState.RuntimeOnly) return text;
                if (click.GetPersistentTarget(0) && click.GetPersistentTarget(0) != target)
                    throw new InvalidOperationException(name + " 已绑定其他对象。");
            }
            Undo.RecordObject(button, Action);
            if (click.GetPersistentEventCount() == 1) UnityEventTools.RemovePersistentListener(click, 0);
            UnityEventTools.AddStringPersistentListener(click, new UnityAction<string>(target.SendCustomEvent), method);
            Record(button);
            return text;
        }

        static SerializedProperty Required(SerializedObject so, string path)
        {
            var property = so.FindProperty(path);
            if (property == null) throw new InvalidOperationException(so.targetObject.name + " 缺少字段 " + path);
            return property;
        }

        static void Sync(UdonSharpBehaviour proxy)
        {
            if (proxy is SleepMusicLyricsController stage)
            {
                SleepMusicConfigUtility.SafeCopyProxyToUdon(stage);
                return;
            }
            var udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            Undo.RecordObject(udon, Action);
            UdonSharpEditorUtility.CopyProxyToUdon(proxy);
            Record(proxy);
            Record(udon);
        }

        static void Record(Object target)
        {
            EditorUtility.SetDirty(target);
            if (PrefabUtility.IsPartOfPrefabInstance(target))
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }
    }
}
