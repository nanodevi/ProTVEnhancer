using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UdonSharpEditor;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components;
using VRC.SDKBase;
using Object = UnityEngine.Object;

// Run in the disposable ClientSim project created by CheckPlayback.
[InitializeOnLoad]
public static class CheckReplay
{
    const string Key = "ProTVEnhancer.Replay";
    const string Scene = "Assets/RuntimeTest.unity";
    const string Direct = "https://example.org/clip.mp4";
    static int step, loads, id, token;
    static string submitter;
    static float next;
    static bool passed = true;
    static Action<VideoError> fail;
    static Action<string> resolve;

    static CheckReplay() => EditorApplication.update += Observe;

    public static void Run()
    {
        if (!Application.isBatchMode || !File.Exists(Scene)) throw new InvalidOperationException("Run CheckPlayback first.");
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        EditorSceneManager.OpenScene(Scene);
        foreach (var q in Object.FindObjectsOfType<MoonNookQueue>(true))
        {
            if (q.tv.name != "First") { q.tv.gameObject.SetActive(false); continue; }
            var settings = new SerializedObject(q.tv);
            settings.FindProperty("defaultVideoManager").intValue = 2; // Unity video
            settings.FindProperty("defaultRetryCount").intValue = 0;
            settings.FindProperty("blitMaterial").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>("Packages/dev.architech.protv/Resources/Materials/TVBlit.mat");
            settings.ApplyModifiedProperties();
            UdonSharpEditorUtility.CopyProxyToUdon(q.tv);
        }
        SessionState.SetFloat(Key, (float)EditorApplication.timeSinceStartup);
        EditorApplication.EnterPlaymode();
    }

    static void Observe()
    {
        int exit = SessionState.GetInt(Key + ".exit", -1);
        if (exit >= 0 && !EditorApplication.isPlayingOrWillChangePlaymode)
        {
            SessionState.EraseInt(Key + ".exit");
            EditorApplication.Exit(exit);
            return;
        }
        float start = SessionState.GetFloat(Key, -1);
        if (start < 0) return;
        if (EditorApplication.timeSinceStartup - start > 65)
        {
            Debug.LogError($"REPLAY_TIMEOUT step={step} loads={loads}");
            SessionState.EraseFloat(Key);
            EditorApplication.Exit(3);
            return;
        }
        if (!EditorApplication.isPlaying || !Application.isPlaying || Time.timeSinceLevelLoad < Mathf.Max(5, next)) return;
        var q = Object.FindObjectsOfType<MoonNookQueue>().Single(x => x.tv.name == "First");
        var field = q.mainInput;
        var u = UdonSharpEditorUtility.GetBackingUdonBehaviour(q);
        var tv = UdonSharpEditorUtility.GetBackingUdonBehaviour(q.tv);
        var player = q.tv.GetComponentInChildren<VRCUnityVideoPlayer>(true);
        int Q(string name) => (int)u.GetProgramVariable(name);
        int Token() => ((int[])u.GetProgramVariable("_tokens"))[0];
        bool Original() => Q("_count") == 1 && id != 0 && Q("_active") == id && Token() == token &&
            q.people[0].text == submitter && q.titles[0].text == "重播测试" && !q.empty.activeSelf;
        void Check(string name, bool ok)
        {
            passed &= ok;
            Debug.Log($"REPLAY {name} ok={ok} count={Q("_count")} id={Q("_active")} failed={Q("_failed")} " +
                $"rev={tv.GetProgramVariable("urlRevision")} loads={loads} playing={player.IsPlaying} " +
                $"row={(q.empty.activeSelf ? "empty" : q.numbers[0].text)} icon={field.placeholder.enabled} alpha={field.textComponent.color.a}");
        }
        void Submit(string url)
        {
            field.SetUrl(new VRCUrl(url));
            field.onEndEdit.Invoke(url);
        }
        float delay = .25f;
        switch (step)
        {
            case 0:
                // Keep metadata downloads offline. Hold decoder callbacks until ProTV finishes dispatching Loading.
                u.SetProgramVariable("driveStage", false);
                VRCUnityVideoPlayer.StartResolveURLCoroutine = (url, resolution, owner, ok, error) =>
                {
                    loads++;
                    if (loads == 1 || loads == 3 || loads == 4) fail = error;
                    else resolve = ok;
                };
                Check("idle", field.placeholder.enabled && field.textComponent.color.a == 0 && field.GetUrl().Get() == q.prefix.Get());
                if (!UnityEngine.EventSystems.EventSystem.current)
                    new GameObject("Event System", typeof(UnityEngine.EventSystems.EventSystem));
                field.ActivateInputField();
                break;
            case 1:
                Check("edit", field.isFocused && !field.placeholder.enabled && field.textComponent.color.a > 0);
                field.DeactivateInputField();
                field.SetUrl(new VRCUrl(Direct));
                break;
            case 2:
                Check("draft", !field.placeholder.enabled && field.textComponent.color.a > 0 && field.GetUrl().Get() == Direct);
                q.titleInput.text = "重播测试";
                Submit(q.prefix.Get() + Direct);
                id = Q("_active");
                token = Token();
                submitter = q.people[0].text;
                break;
            case 3:
                if (fail == null) return;
                Check("submitted", Original() && token != 0 && field.placeholder.enabled && field.GetUrl().Get() == q.prefix.Get());
                fail(VideoError.PlayerError);
                fail = null;
                delay = 4;
                break;
            case 4:
                Check("after-failure", Original() && Q("_failed") == id && q.numbers[0].text == "播放失败");
                var controls = UdonSharpEditorUtility.GetBackingUdonBehaviour(q.controls);
                ((Button)controls.GetProgramVariable("reload")).onClick.Invoke();
                break;
            case 5:
                if (resolve == null) return;
                Check("reload", Original() && q.numbers[0].text == "加载中");
                resolve(Path.GetFullPath(Directory.GetFiles("Library/PackageCache", "Unity Animated Genart 2020.mp4", SearchOption.AllDirectories).First()));
                resolve = null;
                break;
            case 6:
                if (!player.IsPlaying || player.GetTime() < .25f) return;
                Check("playing", Original() && Q("_failed") == 0 && q.numbers[0].text == "播放中" &&
                    (int)tv.GetProgramVariable("urlRevision") == 1 && loads == 2);
                u.SendCustomEvent("_RemoveCurrent");
                Check("removed", Q("_count") == 0 && q.empty.activeSelf);
                Submit(Direct);
                break;
            case 7:
                if (fail == null) return;
                fail(VideoError.PlayerError);
                fail = null;
                delay = 4;
                break;
            case 8:
                Check("direct-failure", Q("_count") == 1 && Q("_failed") != 0);
                Submit(Direct + "?next");
                break;
            case 9:
                if (fail == null) return;
                Check("advance", Q("_count") == 1 && Q("_failed") == 0 && q.titles[0].text == Direct + "?next" && loads == 4);
                id = Q("_active");
                Submit(Direct + "?last");
                fail(VideoError.PlayerError);
                fail = null;
                delay = 1;
                break;
            case 10:
                Check("grace", Q("_count") == 2 && Q("_failed") == id && Q("_active") == id);
                delay = 3;
                break;
            case 11:
                Check("queued-advance", Q("_count") == 1 && Q("_active") != id && Q("_failed") == 0 &&
                    q.titles[0].text == Direct + "?last");
                break;
            case 12:
                if (resolve == null) return;
                Check("next-load", loads == 5 && ((VRCUrl)tv.GetProgramVariable("urlMain")).Get() == Direct + "?last");
                Debug.Log(passed ? "REPLAY_OK" : "REPLAY_FAILED");
                q.tv.gameObject.SetActive(false);
                SessionState.EraseFloat(Key);
                SessionState.SetInt(Key + ".exit", passed ? 0 : 1);
                EditorApplication.ExitPlaymode();
                return;
        }
        next = Time.timeSinceLevelLoad + delay;
        step++;
    }
}
