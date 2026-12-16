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
        SessionState.SetBool(Key,false);
        var queues=Object.FindObjectsOfType<MoonNookQueue>(true);
        bool ok=queues.Length==3;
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
        }
        Debug.Log(ok?"TEST_RUNTIME_OK":"TEST_FAIL play mode");
        // Dispose the TVs while ClientSim still provides networking to their OnDisable callbacks.
        foreach(var queue in queues)queue.tv.gameObject.SetActive(false);
        SessionState.SetInt(Key+"exit",ok?0:1);
        EditorApplication.ExitPlaymode();
    }
}
