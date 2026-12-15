using ArchiTech.ProTV;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components.Video;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MoonNookProTV : TVPlugin
{
    public float loadTimeout;
    public UnityEngine.UI.Text infoDisplay;
    private VPManager _loadingPlayer;
    private float _deadline;
    private bool _timedOut;
    private bool _recovering;

    public override void _TvMediaChange()
    {
        ResetRequest();
        // ProTV sends this after LoadURL and before deciding whether to start the new timer.
        if (tv.loading && tv.errorState == TVErrorState.FAILED)
            tv.errorState = TVErrorState.NONE;
        if (tv.loading && infoDisplay != null) infoDisplay.text = "正在加载…";
    }

    public override void _TvLoading()
    {
        _loadingPlayer = tv.NextManager;
        _deadline = Time.timeSinceLevelLoad + loadTimeout;
        if (loadTimeout > 0f) SendCustomEventDelayedSeconds(nameof(_CheckLoadTimeout), loadTimeout + .5f);
    }

    public void _CheckLoadTimeout()
    {
        // Stopping during a load can leave ProTV waiting for a seek, skipping its usual timeout.
        if (IsTVOwner && tv.loading && _loadingPlayer != null && _loadingPlayer == tv.NextManager &&
            Time.timeSinceLevelLoad >= _deadline && !_loadingPlayer.videoPlayer.IsReady)
            tv._OnVideoPlayerError(VideoError.PlayerError);
    }

    public override void _TvVideoPlayerError()
    {
        if (_timedOut || OUT_ERROR != VideoError.PlayerError || loadTimeout <= 0f ||
            Time.timeSinceLevelLoad < _deadline || tv.errorState != TVErrorState.FAILED ||
            tv.IsLoadingMedia || _loadingPlayer == null || _loadingPlayer != tv.ActiveManager)
        {
            ResetRequest();
            return;
        }
        _timedOut = true;
    }

    public override void _TvMediaReady()
    {
        // A late Ready can start playback without running ProTV's preparation step.
        // Finish the event dispatch before asking that same decoder to prepare again.
        if (_timedOut && tv.errorState == TVErrorState.FAILED && !tv.IsLoadingMedia)
        {
            if (!_recovering) SendCustomEventDelayedFrames(nameof(_RecoverLateReady), 1);
            _recovering = true;
        }
        else ResetRequest();
    }

    public void _RecoverLateReady()
    {
        if (!_recovering) return;
        VPManager manager = _loadingPlayer;
        ResetRequest();
        if (tv.IsStopped || tv.IsLoadingMedia || tv.errorState != TVErrorState.FAILED ||
            !Utilities.IsValid(manager) || manager != tv.NextManager || manager != tv.ActiveManager ||
            !Utilities.IsValid(manager.videoPlayer) || !manager.videoPlayer.IsReady) return;

        tv.loading = true;
        tv._OnVideoPlayerReady();
    }

    public override void _TvStop()
    {
        ResetRequest();
        if (infoDisplay != null) infoDisplay.text = "暂无播放";
    }
    public override void _TvMediaEnd() => ResetRequest();
    public override void _TvLoadingAbort() => ResetRequest();
    public override void _TvVideoPlayerChange() => ResetRequest();

    private void ResetRequest()
    {
        _loadingPlayer = null;
        _timedOut = false;
        _recovering = false;
    }
}
