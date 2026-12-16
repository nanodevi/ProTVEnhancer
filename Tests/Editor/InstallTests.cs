using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UdonSharpEditor;
using ArchiTech.ProTV;
using Nanodevi.ProTVEnhancer.Editor;
using VRC.SDKBase;
using VRC.Udon;
using Object=UnityEngine.Object;

public static class InstallTests
{
    const string TvPath="Packages/dev.architech.protv/Simple (ProTV).prefab";
    const string StagePath="Packages/com.nanodevi.sleep-music-player/Prefabs/SleepMusicStage (Lyrics & Cover Only).prefab";
    const string Default="https://api.kipfel.link/v4/vrc?world=ktv&url=";
    const string Host="https://media.example.org";
    const string Prefix=Host+"/play?url=";
    static int count;
    static void Check(bool condition, string hint)
    {
        if(!condition)throw new Exception("TEST_FAIL "+hint);
        count++;
    }
    static GameObject Add(string path, Transform parent=null)
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
        return (GameObject)(parent ? PrefabUtility.InstantiatePrefab(prefab,parent) : PrefabUtility.InstantiatePrefab(prefab));
    }
    static T Read<T>(UdonSharp.UdonSharpBehaviour obj,string field)
    {
        var udon=UdonSharpEditorUtility.GetBackingUdonBehaviour(obj);
        bool found=udon.publicVariables.TryGetVariableValue<T>(field,out var data);
        Check(found,obj.name+" missing Udon "+field);
        return data;
    }
    static void Rows(SleepMusicLyricsController stage)
    {
        var rows=Read<Text[]>(stage,"translationLineTexts");
        Check(rows.Length==5 && rows.Distinct().Count()==5 && rows[2]==stage.activeTranslationText,"row identity");
        var prop=new SerializedObject(stage).FindProperty("translationLineTexts");
        for(int i=0;i<5;i++)
        {
            var t=rows[i];
            Check(t && t.font && t.enabled && t.gameObject.activeSelf && t==prop.GetArrayElementAtIndex(i).objectReferenceValue && !t.raycastTarget && t.transform.parent==stage.musicStageRoot.transform,"row "+i);
        }
    }
    static void CheckSetup(MoonNookQueue q,string url,bool checkText=true)
    {
        var st=q.stage; var tv=q.tv;
        Check(st && st.coordinateDownloads && q.driveStage && q.danmakuLabel,"coordinated queue");
        var ui=new SerializedObject(q.controls);
        Check(ui.FindProperty("mainUrlDefault.url").stringValue==url && q.prefix.Get()==url && st.fixedInputPrefix.Get()==url,"proxy prefix");
        Check(st.urlInputField==q.mainInput && q.mainInput.name=="MainUrl","main input");
        if(checkText) {
            Check(q.mainInput.GetUrl().Get()==url && VRCUrl.IsNullOrEmpty(q.altInput.GetUrl()),"input values");
            Check(new SerializedObject(q.mainInput).FindProperty("m_Text").stringValue==url && string.IsNullOrEmpty(new SerializedObject(q.altInput).FindProperty("m_Text").stringValue),"serialized input content main/alt");
        }
        Check(st.playerSubmitTarget==UdonSharpEditorUtility.GetBackingUdonBehaviour(q) && st.playerSubmitEvent=="_Submit","submit route");
        Check(Read<VRCUrl>(q.controls,"mainUrlDefault").Get()==url && Read<VRCUrl>(q,"prefix").Get()==url &&
              Read<VRCUrl>(st,"fixedInputPrefix").Get()==url,"Udon prefixes");
        Check(Read<string>(st,"playerSubmitEvent")=="_Submit" && Read<UdonBehaviour>(st,"playerSubmitTarget")==st.playerSubmitTarget,"Udon submit");
        Check(Read<bool>(q,"driveStage") && Read<bool>(st,"coordinateDownloads"),"Udon drive");
        Check(Read<UdonBehaviour>(q,"stage")==UdonSharpEditorUtility.GetBackingUdonBehaviour(st),"Udon stage");
        Check(st.videoPlayers.Length==3 && st.videoPlayers.All(v=>v && v.transform.IsChildOf(tv.transform)),"decoder selection");
        Check(tv.GetComponentsInChildren<MoonNookQueue>(true).Length==1 && tv.GetComponentsInChildren<MoonNookProTV>(true).Length==1,"single queue/recovery");
        foreach(var control in new[]{"mainUrlInput","alternateUrlInput","sendInputs","play","skip"})
        {
            var field=ui.FindProperty(control).objectReferenceValue;
            var calls=new SerializedObject(field).FindProperty((control.EndsWith("Input")?"m_OnEndEdit":"m_OnClick")+".m_PersistentCalls.m_Calls");
            int active=0;
            for(int j=0;j<calls.arraySize;j++){
                var ev=calls.GetArrayElementAtIndex(j);
                if(ev.FindPropertyRelative("m_CallState").intValue==0)continue;
                active++;
                Check(ev.FindPropertyRelative("m_Target").objectReferenceValue==st.playerSubmitTarget,"event target "+control);
            }
            Check(active==1&&calls.arraySize==2,"event count "+control);
        }
        Rows(st);
        string message=SleepMusicConfigUtility.RunDiagnostics(st,out var level);
        Check(level==MessageType.Info,"diagnostics "+message);
    }
    public static void Run()
    {
        if(!Application.isBatchMode || System.IO.File.Exists("Assets/InstallTest.unity"))
            throw new InvalidOperationException("Use an empty disposable batch test project.");
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        foreach(string file in System.IO.Directory.GetFiles("Packages/com.nanodevi.sleep-music-player/Prefabs","SleepMusicStage*.prefab"))
        {
            var fresh=Add(file.Replace('\\','/'));
            Rows(fresh.GetComponentInChildren<SleepMusicLyricsController>(true));
            Object.DestroyImmediate(fresh);
        }
        var tv=Add(TvPath).GetComponent<TVManager>();
        tv.name="First";
        var q=ProTVInstaller.Install(tv,true).GetComponent<MoonNookQueue>();
        CheckSetup(q,Default);
        var st=q.stage;
        var width=((RectTransform)((Slider)new SerializedObject(q.controls).FindProperty("volume").objectReferenceValue).transform).rect.width;
        Check(ProTVInstaller.Install(tv,true).GetComponent<MoonNookQueue>()==q && tv.GetComponentsInChildren<SleepMusicLyricsController>(true).Length==1,"repeat");
        Check(width==((RectTransform)((Slider)new SerializedObject(q.controls).FindProperty("volume").objectReferenceValue).transform).rect.width,"slider");
        CheckSetup(q,Default);
        Debug.Log("TEST_PASS combined and repeat");
        st.apiDomain=Prefix;
        st.coverPathTemplate="/s/{slot}/cover-gpu.png";
        q.altInput.SetUrl(new VRCUrl(Default));
        SleepMusicConfigUtility.ApplyAndSync(st);
        Check(st.apiDomain==Host && st.directPathTemplate=="/play?url=" && st.coverGpuUrls.All(v=>v.Get().StartsWith(Host+"/s/")),"split full prefix");
        CheckSetup(q,Prefix);
        st.apiDomain="wrong value";
        Check(!SleepMusicConfigUtility.TryEndpoint(st,out _,out _,out _),"malformed domain");
        st.apiDomain="https://example.org/play?url=";st.directPathTemplate="/other?url=";
        Check(!SleepMusicConfigUtility.TryEndpoint(st,out _,out _,out _),"conflicting route");
        st.apiDomain=Host;st.directPathTemplate="/play?url=";
        q.altInput.SetUrl(new VRCUrl("https://example.org/alt"));
        q.mainInput.SetUrl(new VRCUrl("https://example.org/main"));
        SleepMusicConfigUtility.ApplyAndSync(st);
        Check(q.mainInput.GetUrl().Get()=="https://example.org/main"&&q.altInput.GetUrl().Get()=="https://example.org/alt","preserve user content");
        q.altInput.SetUrl(VRCUrl.Empty);q.mainInput.SetUrl(st.fixedInputPrefix);
        Debug.Log("TEST_PASS change API, stale alt, validation and user links");
        var second=Add(TvPath).GetComponent<TVManager>();
        second.name="Second";
        var other=ProTVInstaller.Install(second).GetComponent<MoonNookQueue>();
        Check(!other.stage && !other.driveStage && VRCUrl.IsNullOrEmpty(other.prefix),"basic queue");
        var late=Add(StagePath,second.transform).GetComponent<SleepMusicLyricsController>();
        SleepMusicConfigUtility.AutoBindAnyPlayer(late);
        CheckSetup(other,Default);
        CheckSetup(q,Prefix);
        Debug.Log("TEST_PASS enhancer first, scoped stage binding");
        var third=Add(TvPath).GetComponent<TVManager>();
        third.name="Third";
        var external=Add(StagePath).GetComponent<SleepMusicLyricsController>();
        SleepMusicConfigUtility.BindFromTargetObject(external,third.gameObject);
        Check(external.playerSubmitEvent=="ChangeMedia"&&external.urlInputField.name=="MainUrl","ProTV native binding");
        external.apiDomain=Host;external.directPathTemplate="/play?url=";
        SleepMusicConfigUtility.ApplyAndSync(external);
        var last=ProTVInstaller.Install(third,true).GetComponent<MoonNookQueue>();
        Check(last.stage==external,"external reuse");
        CheckSetup(last,Prefix);
        Debug.Log("TEST_PASS SleepMusic first, external bound stage");
        var prop=new SerializedObject(late);
        prop.FindProperty("translationLineTexts").GetArrayElementAtIndex(0).objectReferenceValue=null;
        prop.ApplyModifiedProperties();
        late.urlInputField=other.altInput;late.playerSubmitEvent="";
        other.prefix=VRCUrl.Empty;
        var report=SleepMusicConfigUtility.RunDiagnostics(late,out var severity);
        Check(severity!=MessageType.Info && report.Contains("五行")&&report.Contains("主输入框")&&report.Contains("队列"),"diagnose old setup "+report);
        ProTVInstaller.Install(second);
        CheckSetup(other,Default);
        Check(late.musicStageRoot.transform.Cast<Transform>().Count(x=>x.name=="LyricTranslation_0")==1,"legacy row reused");
        Debug.Log("TEST_PASS detect and repair old scene");
        // Simulate an unpacked pre-upgrade install with only the active translation present.
        var old=Add(StagePath);
        PrefabUtility.UnpackPrefabInstance(old,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
        var oldStage=old.GetComponent<SleepMusicLyricsController>();
        var oldUdon=UdonSharpEditorUtility.GetBackingUdonBehaviour(oldStage);
        oldUdon.publicVariables.RemoveVariable("translationLineTexts");
        foreach(int i in new[]{0,1,3,4})Object.DestroyImmediate(oldStage.musicStageRoot.transform.Find("LyricTranslation_"+i).gameObject);
        SleepMusicConfigUtility.EnsureCurvedAssetsAndLayout(oldStage);
        SleepMusicConfigUtility.SafeCopyProxyToUdon(oldStage);
        Rows(oldStage);
        Object.DestroyImmediate(old);
        Debug.Log("TEST_PASS unpacked migration and Udon arrays");
        var fourth=Add(TvPath).GetComponent<TVManager>();
        ProTVInstaller.Install(fourth,true);
        Undo.FlushUndoRecordObjects();
        Undo.PerformUndo();
        Check(fourth && !fourth.GetComponentInChildren<MoonNookQueue>(true) && !fourth.GetComponentInChildren<SleepMusicLyricsController>(true),"undo combined install");
        Object.DestroyImmediate(fourth.gameObject);
        Debug.Log("TEST_PASS undo");
        var extra=Add(StagePath,tv.transform);
        bool rejected=false;
        try {ProTVInstaller.Install(tv,true);} catch(InvalidOperationException){rejected=true;}
        Check(rejected&&q.stage==st,"duplicate stage guard");
        Object.DestroyImmediate(extra);
        CheckSetup(q,Prefix);
        Debug.Log("TEST_PASS duplicate refusal");
        Check(EditorSceneManager.SaveScene(scene,"Assets/InstallTest.unity"),"save");
        EditorSceneManager.OpenScene("Assets/InstallTest.unity",OpenSceneMode.Single);
        foreach(var restored in Object.FindObjectsOfType<MoonNookQueue>(true))
        {
            var expected=restored.tv.name=="Second"?Default:Prefix;
            Check(new SerializedObject(restored.controls).FindProperty("mainUrlDefault.url").stringValue==expected && restored.prefix.Get()==expected && restored.stage.fixedInputPrefix.Get()==expected,"saved proxies");
            // The SDK migrates older ProTV prefab instances on load and clears its temporary Udon store.
            foreach(var item in new UdonSharp.UdonSharpBehaviour[]{restored.controls,restored.stage,restored})
                UdonSharpEditorUtility.CopyProxyToUdon(item);
            CheckSetup(restored,expected,false);
        }
        Check(Object.FindObjectsOfType<MoonNookQueue>().Length==3,"scene reload");
        Debug.Log("TEST_SUCCESS "+count);
    }
}
