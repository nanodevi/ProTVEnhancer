using System;
using ArchiTech.ProTV;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;

namespace Nanodevi.ProTVEnhancer.Editor
{
    public static class QueuePanel
    {
        const string Action = "ProTV 播放队列";
        const int Width = 1760, Height = 224;
        static readonly Color Ink = new Color32(34, 32, 36, 255);
        static readonly Color Gold = new Color32(245, 199, 132, 255);
        static readonly Color Paper = new Color32(255, 241, 215, 255);
        static readonly Color Quiet = new Color32(205, 193, 182, 255);

        public static Canvas Install(Transform media, TVManager tv, MediaControls controls,
            SleepMusicLyricsController stage, Text info, string name, Vector3 position, Quaternion rotation, float scale)
        {
            var prefix = stage && !VRC.SDKBase.VRCUrl.IsNullOrEmpty(stage.fixedInputPrefix) ? stage.fixedInputPrefix : VRC.SDKBase.VRCUrl.Empty;
            var node = media.Find(name);
            var queue = node ? node.GetComponent<MoonNookQueue>() : null;
            if (controls.queue || (node && (!queue || queue.tv != tv)))
                throw new InvalidOperationException(tv.name + " 已绑定其他播放队列。");

            var so = new SerializedObject(controls);
            var main = (VRCUrlInputField)so.FindProperty("mainUrlInput").objectReferenceValue;
            var alt = (VRCUrlInputField)so.FindProperty("alternateUrlInput").objectReferenceValue;
            var title = (InputField)so.FindProperty("titleInput").objectReferenceValue;
            var send = (Button)so.FindProperty("sendInputs").objectReferenceValue;
            var skip = (Button)so.FindProperty("skip").objectReferenceValue;
            var play = (Button)so.FindProperty("play").objectReferenceValue;
            if (!main || !alt || !title || !send || !skip || !play)
                throw new InvalidOperationException(tv.name + " 缺少队列所需的输入控件。");

            if (!queue)
            {
                var root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                Undo.RegisterCreatedObjectUndo(root, Action);
                root.layer = controls.gameObject.layer;
                var rect = (RectTransform)root.transform;
                rect.SetParent(media, false);
                rect.sizeDelta = new Vector2(Width, Height);
                rect.localPosition = position;
                rect.localRotation = rotation;
                rect.localScale = Vector3.one * scale;
                root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                var box = root.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(Width, Height, 1);
                root.AddComponent<VRCUiShape>();
                queue = root.AddUdonSharpComponent<MoonNookQueue>();
                Build(rect, queue, info.font);
            }
            if (queue.tv != tv || queue.controls != controls || queue.stage != stage || queue.mainInput != main || queue.altInput != alt ||
                     queue.titleInput != title || queue.info != info || queue.prefix == null || queue.prefix.Get() != prefix.Get())
            {
                Undo.RecordObject(queue, Action);
                queue.tv = tv;
                queue.controls = controls;
                queue.stage = stage;
                queue.mainInput = main;
                queue.altInput = alt;
                queue.titleInput = title;
                queue.info = info;
                queue.prefix = prefix;
                var backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(queue);
                Undo.RecordObject(backing, Action);
                UdonSharpEditorUtility.CopyProxyToUdon(queue);
                backing.SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
                EditorUtility.SetDirty(backing);
                EditorUtility.SetDirty(queue);
            }

            var before = UdonSharpEditorUtility.GetBackingUdonBehaviour(controls);
            var after = UdonSharpEditorUtility.GetBackingUdonBehaviour(queue);
            Route(main, "m_OnEndEdit", before, "EndEditUrlInput", after, nameof(MoonNookQueue._EndEdit));
            Route(alt, "m_OnEndEdit", before, "EndEditUrlInput", after, nameof(MoonNookQueue._EndEdit));
            Route(send, "m_OnClick", before, "ChangeMedia", after, nameof(MoonNookQueue._Submit));
            Route(skip, "m_OnClick", before, "Skip", after, nameof(MoonNookQueue._Skip));
            Route(play, "m_OnClick", before, "Play", after, nameof(MoonNookQueue._Play));
            return queue.GetComponent<Canvas>();
        }

        static void Route(Component control, string field, UdonBehaviour oldTarget, string oldEvent,
            UdonBehaviour target, string newEvent)
        {
            var so = new SerializedObject(control);
            var calls = so.FindProperty(field + ".m_PersistentCalls.m_Calls");
            if (calls.arraySize == 0)
            {
                // On a fresh ProTV prefab the SDK waits until build time to add this listener.
                Undo.RecordObject(control, Action);
                UnityEventBase evt = control is Button button
                    ? (UnityEventBase)button.onClick : ((VRCUrlInputField)control).onEndEdit;
                UnityEventTools.AddStringPersistentListener(evt, oldTarget.SendCustomEvent, oldEvent);
                so.Update();
                calls = so.FindProperty(field + ".m_PersistentCalls.m_Calls");
            }
            // ProTV restores missing listeners at build time and when entering Play Mode.
            // Leave its original call present but disabled, including on existing installations.
            int native = -1, routed = -1;
            for (int i = 0; i < calls.arraySize; i++)
            {
                var call = calls.GetArrayElementAtIndex(i);
                if (call.FindPropertyRelative("m_MethodName").stringValue != nameof(UdonBehaviour.SendCustomEvent)) continue;
                var receiver = call.FindPropertyRelative("m_Target");
                var argument = call.FindPropertyRelative("m_Arguments.m_StringArgument");
                if (receiver.objectReferenceValue == oldTarget && argument.stringValue == oldEvent)
                    native = i;
                else if (receiver.objectReferenceValue == target && argument.stringValue == newEvent)
                {
                    if (routed == -1) routed = i;
                }
                else continue;
                call.FindPropertyRelative("m_CallState").intValue = (int)(i == routed
                    ? UnityEventCallState.RuntimeOnly : UnityEventCallState.Off);
            }
            if (native == -1 && routed == -1)
                throw new InvalidOperationException(control.name + " 未找到预期的 ProTV 提交事件。");
            if (native == -1 || routed == -1)
            {
                int index = native == -1 ? routed : native;
                calls.InsertArrayElementAtIndex(index);
                var copy = calls.GetArrayElementAtIndex(index);
                copy.FindPropertyRelative("m_Target").objectReferenceValue = native == -1 ? oldTarget : target;
                copy.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue = native == -1 ? oldEvent : newEvent;
                copy.FindPropertyRelative("m_CallState").intValue = (int)(native == -1
                    ? UnityEventCallState.Off : UnityEventCallState.RuntimeOnly);
            }
            so.ApplyModifiedProperties();
        }

        static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.sizeDelta = new Vector2(w, h);
            rect.anchoredPosition = new Vector2(x + w / 2, -y - h / 2);
            return rect;
        }

        static Image Fill(RectTransform rect, Color color)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = color;
            return image;
        }

        static void Build(RectTransform root, MoonNookQueue queue, Font font)
        {
            var target = UdonSharpEditorUtility.GetBackingUdonBehaviour(queue);
            Text Label(Transform parent, string name, string value, int size, Color color, float x, float y,
                float w, float h, TextAnchor align = TextAnchor.MiddleLeft)
            {
                var t = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Text>();
                t.font = font;
                t.fontSize = size;
                t.alignment = align;
                t.color = color;
                t.raycastTarget = false;
                t.supportRichText = false;
                t.resizeTextForBestFit = true;
                t.resizeTextMinSize = size * 2 / 3;
                t.resizeTextMaxSize = size;
                t.text = value;
                return t;
            }
            Button Key(Transform parent, string name, string caption, float x, float y, float w, string method)
            {
                var rect = Rect(parent, name, x, y, w, 58);
                var image = Fill(rect, Color.white);
                image.raycastTarget = true;
                var b = rect.gameObject.AddComponent<Button>();
                b.targetGraphic = image;
                b.navigation = new Navigation { mode = Navigation.Mode.None };
                var colors = b.colors;
                colors.normalColor = new Color32(78, 62, 54, 255);
                colors.highlightedColor = new Color32(133, 90, 64, 255);
                colors.pressedColor = new Color32(101, 74, 56, 255);
                colors.disabledColor = new Color32(48, 43, 44, 255);
                b.colors = colors;
                Label(rect, "Label", caption, 29, Gold, 0, 0, w, 58, TextAnchor.MiddleCenter);
                UnityEventTools.AddStringPersistentListener(b.onClick, new UnityAction<string>(target.SendCustomEvent), method);
                return b;
            }

            Fill(root, new Color32(151, 112, 77, 255));
            Fill(Rect(root, "Inset", 3, 3, Width - 6, Height - 6), Ink);
            Fill(Rect(root, "Spine", 351, 24, 2, 176), new Color32(102, 82, 69, 255));
            Label(root, "Heading", "播放队列", 43, Paper, 30, 23, 198, 65);
            queue.countLabel = Label(root, "Count", "0 项", 32, Gold, 222, 26, 95, 62, TextAnchor.MiddleRight);
            queue.previous = Key(root, "Previous", "上一页", 26, 126, 102, nameof(MoonNookQueue._PreviousPage));
            queue.next = Key(root, "Next", "下一页", 223, 126, 102, nameof(MoonNookQueue._NextPage));
            queue.previous.interactable = queue.next.interactable = false;
            queue.pageLabel = Label(root, "Page", "1 / 1", 27, Quiet, 131, 126, 89, 58, TextAnchor.MiddleCenter);
            queue.empty = Rect(root, "Empty", 396, 0, 1310, Height).gameObject;
            Label(queue.empty.transform, "Title", "还没有点播", 39, Paper, 0, 43, 1240, 62);
            Label(queue.empty.transform, "Hint", "在播放器里提交链接，视频和音乐会按顺序播放", 31, Quiet, 0, 113, 1270, 56);

            queue.numbers = new Text[3];
            queue.titles = new Text[3];
            queue.people = new Text[3];
            queue.remove = new Button[3];
            string[] events = { nameof(MoonNookQueue._RemoveCurrent), nameof(MoonNookQueue._RemoveFirst),
                nameof(MoonNookQueue._RemoveSecond) };
            for (int i = 0; i < 3; i++)
            {
                var row = Rect(root, "Item " + i, 370, 11 + i * 68, 1370, 66);
                if (i == 0) Fill(row, new Color32(58, 48, 45, 255));
                queue.numbers[i] = Label(row, "Number", "", 30, Gold, 3, 0, 126, 66, TextAnchor.MiddleCenter);
                queue.titles[i] = Label(row, "Title", "", 34, Paper, 146, 0, 775, 66);
                queue.people[i] = Label(row, "Added by", "", 30, Quiet, 943, 0, 298, 66);
                queue.remove[i] = Key(row, "Remove", "移除", 1256, 4, 106, events[i]);
                row.gameObject.SetActive(false);
            }
        }
    }
}
