using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UdonSharpEditor;
using VRC.SDK3.Components;
using VRC.SDKBase;
using System.Linq;

[InitializeOnLoad]
public static class CheckPlayback
{
    const string Key="SleepMusicTest.play";
    const string Direct="http://127.0.0.1:41988/video.mp4?part=1";
    const string Second="http://127.0.0.1:41988/video.mp4?part=2";
    static bool submitted;
    static bool ok;
    static float submittedAt;
    static CheckPlayback() {EditorApplication.update+=Observe;}
    public static void Run()
    {
        if(!Application.isBatchMode || !System.IO.File.Exists("Assets/InstallTest.unity") ||
           System.IO.File.Exists("Assets/RuntimeTest.unity"))
            throw new System.InvalidOperationException("Run only in a fresh batch test project after InstallTests.");
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        var scene=EditorSceneManager.OpenScene("Assets/InstallTest.unity");
        var descriptor=new GameObject("VRCWorld").AddComponent<VRCSceneDescriptor>();
        descriptor.spawns = new[]{new GameObject("Spawn").transform};
        descriptor.spawns[0].position=new Vector3(0,0,-3);
        var floor=GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position=new Vector3(0,-.55f,0);floor.transform.localScale=new Vector3(30,1,30);
        new GameObject("Main Camera",typeof(Camera),typeof(AudioListener)).tag="MainCamera";
        EditorSceneManager.SaveScene(scene,"Assets/RuntimeTest.unity");
        SessionState.SetBool(Key,true);
        SessionState.SetFloat(Key+"start",(float)EditorApplication.timeSinceStartup);
        EditorApplication.EnterPlaymode();
    }
    static void Observe()
    {
        int exit=SessionState.GetInt(Key+"exit",-1);
        if(exit>=0 && !EditorApplication.isPlayingOrWillChangePlaymode)
        {
            SessionState.EraseInt(Key+"exit");
            EditorApplication.Exit(exit);
            return;
        }
        if(!SessionState.GetBool(Key,false))return;
        if(EditorApplication.timeSinceStartup-SessionState.GetFloat(Key+"start",0)>48){
            Debug.LogError("TEST_FAIL play mode timeout");SessionState.SetBool(Key,false);EditorApplication.Exit(3);return;
        }
        if(!EditorApplication.isPlaying || !Application.isPlaying || Time.timeSinceLevelLoad<5)return;
        var queues=Object.FindObjectsOfType<MoonNookQueue>(true);
        if(submitted)
        {
            if(Time.timeSinceLevelLoad-submittedAt<1.5f)return;
            SessionState.SetBool(Key,false);
            foreach(var q in queues)CheckDirect(q);
            Debug.Log(ok?"TEST_RUNTIME_OK":"TEST_FAIL play mode");
            // Dispose the TVs while ClientSim still provides networking to their OnDisable callbacks.
            foreach(var queue in queues)queue.tv.gameObject.SetActive(false);
            SessionState.SetInt(Key+"exit",ok?0:1);
            EditorApplication.ExitPlaymode();
            return;
        }
        submitted=true;
        submittedAt=Time.timeSinceLevelLoad;
        ok=queues.Length==3;
        foreach(var q in queues)
        {
            string expected=q.tv.name=="Second"?"https://api.kipfel.link/v4/vrc?world=ktv&url=":"https://media.example.org/play?url=";
            var u=UdonSharpEditorUtility.GetBackingUdonBehaviour(q);
            var st=UdonSharpEditorUtility.GetBackingUdonBehaviour(q.stage);
            var rows=st.GetProgramVariable("translationLineTexts") as UnityEngine.UI.Text[];
            bool main=q.mainInput.GetUrl()?.Get()==expected;
            bool alt=VRCUrl.IsNullOrEmpty(q.altInput.GetUrl());
            bool ready=(u.GetProgramVariable("prefix") as VRCUrl)?.Get()==expected;
            bool five=rows!=null && rows.Length==5 && rows.All(t=>t);
            Debug.Log("TEST_RUNTIME "+q.tv.name+" main="+main+" altEmpty="+alt+" queue="+ready+" rows="+five+" time="+Time.timeSinceLevelLoad);
            ok &= main && alt && ready && five;
            // Exercise the installed end-edit listener and the native fallback separately.
            if(q.tv.name=="Second")q.altInput.SetUrl(q.prefix);
            q.mainInput.SetUrl(new VRCUrl(Direct));
            if(q.tv.name=="Third")
                UdonSharpEditorUtility.GetBackingUdonBehaviour(q.controls).SendCustomEvent("EndEditUrlInput");
            else q.mainInput.onEndEdit.Invoke(Direct);
        }
    }

    static void CheckDirect(MoonNookQueue q)
    {
        var u=UdonSharpEditorUtility.GetBackingUdonBehaviour(q);
        var tv=UdonSharpEditorUtility.GetBackingUdonBehaviour(q.tv);
        int Count() => (int)u.GetProgramVariable("_count");
        int Revision() => (int)tv.GetProgramVariable("urlRevision");
        bool Current() => Count()==1 && (int)u.GetProgramVariable("_active")!=0 &&
            Revision()==1 && (int)u.GetProgramVariable("_revision")==Revision() &&
            ((VRCUrl)tv.GetProgramVariable("urlMain")).Get()==Direct &&
            q.titles[0].gameObject.activeInHierarchy && q.titles[0].text==Direct && !q.empty.activeSelf;
        bool current=Current() && q.mainInput.GetUrl().Get()==q.prefix.Get() && VRCUrl.IsNullOrEmpty(q.altInput.GetUrl());
        u.SendCustomEvent("_TvMediaChange");
        bool once=Current();
        q.mainInput.SetUrl(new VRCUrl(Second));
        q.mainInput.onEndEdit.Invoke(Second);
        bool waiting=Count()==2 && q.titles[1].text==Second && q.titles[0].text==Direct && Revision()==1;
        // Remove the resolver item in this frame, before the download scheduler can run.
        string parsed=q.prefix.Get()+"https://example.org/song";
        q.mainInput.SetUrl(new VRCUrl(parsed));
        q.mainInput.onEndEdit.Invoke(parsed);
        bool gateway=Count()==3 && q.titles[2].text=="正在获取标题…";
        u.SendCustomEvent("_RemoveSecond");
        q.titleInput.text="自定义标题";
        q.mainInput.SetUrl(new VRCUrl(Direct));
        ((UnityEngine.UI.Button)UdonSharpEditorUtility.GetBackingUdonBehaviour(q.controls)
            .GetProgramVariable("sendInputs")).onClick.Invoke();
        bool named=Count()==3 && q.titles[2].text=="自定义标题" && Revision()==1;
        Debug.Log($"TEST_DIRECT {q.tv.name} current={current} once={once} waiting={waiting} gateway={gateway} named={named}");
        ok &= current && once && waiting && gateway && named;
    }
}
