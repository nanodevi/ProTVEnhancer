using ArchiTech.ProTV;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class MoonNookQueue : TVPlugin
{
    public MediaControls controls;
    public SleepMusicLyricsController stage;
    public MoonNookQueue secondRoom;
    [HideInInspector] public bool driveStage;
    [HideInInspector] public Text danmakuLabel;
    private string _stageUrl = "";
    private int _stageRevision;
    public VRCUrlInputField mainInput, altInput;
    public InputField titleInput;
    public VRCUrl prefix;
    public Text info, countLabel, pageLabel;
    public Text[] numbers, titles, people;
    public Button[] remove;
    public Button previous, next;
    public GameObject empty;
    private Image _urlIcon;
    private Text _urlText;
    private float _urlTextAlpha;

    private const int Capacity = 20;
    [UdonSynced] private int _count, _serial, _active;
    [UdonSynced] private int[] _ids = new int[Capacity];
    [UdonSynced] private int[] _authors = new int[Capacity];
    [UdonSynced] private string[] _names = new string[Capacity];
    [UdonSynced] private string[] _titles = new string[Capacity];
    [UdonSynced] private VRCUrl[] _main = new VRCUrl[Capacity];
    [UdonSynced] private VRCUrl[] _alt = new VRCUrl[Capacity];

    [UdonSynced] private int _revision, _failed, _failedAt;
    [UdonSynced] private bool _stopped;
    [UdonSynced] private int[] _tokens = new int[Capacity];
    // Remember completed requests as well, so a late retry cannot put a removed song back.
    [UdonSynced] private int[] _donePlayers = new int[32], _doneTokens = new int[32];
    [UdonSynced] private int _doneCursor;
    private int _pending, _attempt, _lastToken;
    private VRCUrl _sentMain, _sentAlt;
    private string _sentInput, _sentTitle;
    private float _retrySubmitAt, _settleUntil, _mismatchSince;

    private const int MaxTitleAttempts = 3;
    [UdonSynced] private int[] _titleFailures = new int[Capacity];
    private float[] _retryAt = new float[Capacity];
    private int _page, _fetching;
    private string _fetchUrl, _message, _displayedTitle;
    private float _until, _nextText, _nextCover;
    private bool _preferSecond, _coverSecond;
    private int[] _visible = new int[3];

    public override void Start()
    {
        if (init) return;
        for (int i = _count; i < Capacity; i++)
        {
            _main[i] = _alt[i] = VRCUrl.Empty;
            _titles[i] = _names[i] = "";
        }
        base.Start();
        if (mainInput != null && !VRCUrl.IsNullOrEmpty(prefix))
        {
            if (mainInput.placeholder != null) _urlIcon = mainInput.placeholder.GetComponent<Image>();
            _urlText = mainInput.textComponent;
            if (_urlText != null) _urlTextAlpha = _urlText.color.a;
        }
        Draw();
        SendCustomEventDelayedSeconds(nameof(_Tick), .5f);
    }

    private void LateUpdate()
    {
        // Unity hides the placeholder for any nonempty value, including the default prefix.
        // Leave the actual URL and caret alone, and keep unsubmitted edits visible.
        if (_urlIcon == null || _urlText == null || !mainInput.isActiveAndEnabled) return;
        bool focused = mainInput.isFocused;
        Color color = _urlText.color;
        if (!focused && _urlIcon.enabled && color.a == 0f) return;
        bool showIcon = false;
        if (!focused)
        {
            VRCUrl value = mainInput.GetUrl();
            showIcon = VRCUrl.IsNullOrEmpty(value) || IsPlaceholder(value);
        }
        float alpha = showIcon ? 0f : _urlTextAlpha;
        if (color.a != alpha)
        {
            color.a = alpha;
            _urlText.color = color;
        }
        if (_urlIcon.enabled != showIcon) _urlIcon.enabled = showIcon;
    }

    public void _EndEdit()
    {
        if ((altInput.IsActive() || titleInput.IsActive()) &&
            !Input.GetKey(KeyCode.Return) && !Input.GetKey(KeyCode.KeypadEnter)) return;
        _Submit();
    }

    public void _Submit()
    {
        VRCUrl main = mainInput.GetUrl();
        VRCUrl alt = AlternateUrl();
        if (VRCUrl.IsNullOrEmpty(main) || IsPlaceholder(main)) main = alt;
        if (VRCUrl.IsNullOrEmpty(main)) return;
        if (IncompleteLink(main) || IncompleteLink(alt))
        {
            Message("链接不完整，请粘贴包含 https:// 的完整地址");
            return;
        }
        if (!tv.CanPlayMedia || !tv._CheckDomainWhitelist(main.Get(), alt.Get()))
        {
            Message("当前无权提交此链接");
            return;
        }
        if (_count >= Capacity && _pending == 0)
        {
            Message("播放队列已满");
            return;
        }
        string raw = VRCUrl.IsNullOrEmpty(mainInput.GetUrl()) ? "" : mainInput.GetUrl().Get();
        if (_pending != 0)
        {
            if (_attempt < 3)
            {
                Message("正在确认上一条点播，请稍候");
                return;
            }
            if (raw == _sentInput && alt.Get() == _sentAlt.Get() && titleInput.text == _sentTitle)
            {
                _attempt = 0;
                SendSubmission();
                return;
            }
        }
        int token = Networking.GetServerTimeInMilliseconds();
        if (token == 0) token = 1;
        if (_lastToken != 0 && token - _lastToken <= 0) token = _lastToken + 1;
        _pending = _lastToken = token == 0 ? 1 : token;
        _sentMain = main;
        _sentInput = raw;
        _sentAlt = alt;
        _sentTitle = titleInput.text;
        _attempt = 0;
        SendSubmission();
    }

    private void SendSubmission()
    {
        _attempt++;
        _retrySubmitAt = Time.time + 6f;
        if (IsOwner) Add(localPlayer, _pending, _sentMain, _sentAlt, Caption(_sentTitle));
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestAdd),
            _pending, _sentMain, _sentAlt, Caption(_sentTitle));
    }

    private bool IsPlaceholder(VRCUrl url)
    {
        return !VRCUrl.IsNullOrEmpty(prefix) && url.Get() == prefix.Get();
    }

    private VRCUrl AlternateUrl()
    {
        // An older installation may still have the default prefix in the hidden alternate field.
        VRCUrl alt = altInput.GetUrl();
        return VRCUrl.IsNullOrEmpty(alt) || IsPlaceholder(alt) ? VRCUrl.Empty : alt;
    }

    private bool IsGateway(string url)
    {
        return !VRCUrl.IsNullOrEmpty(prefix) && url.StartsWith(prefix.Get());
    }

    private bool IncompleteLink(VRCUrl url)
    {
        if (VRCUrl.IsNullOrEmpty(url)) return false;
        string value = url.Get();
        bool gateway = IsGateway(value);
        if (gateway) value = value.Substring(prefix.Get().Length);
        string lower = value.ToLower();
        if (gateway && (lower.StartsWith("https%3a%2f%2f") || lower.StartsWith("http%3a%2f%2f")))
            lower = lower.Replace("%3a", ":").Replace("%2f", "/");
        int scheme = lower.IndexOf("://");
        if (scheme < 1 || scheme + 3 >= lower.Length) return true;
        if (!gateway) return false;
        if (!lower.StartsWith("https://") && !lower.StartsWith("http://")) return true;
        int path = lower.IndexOf("/", scheme + 3);
        return path <= scheme + 3 || path == lower.Length - 1;
    }

    [NetworkCallable]
    public void RequestAdd(int token, VRCUrl main, VRCUrl alt, string title)
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!IsOwner || !Utilities.IsValid(caller) || token == 0) return;
        Add(caller, token, main, alt, Caption(title));
    }

    private int Lookup(int playerId, int token)
    {
        for (int i = 0; i < _count; i++)
            if (_authors[i] == playerId && _tokens[i] == token) return i + 1;
        for (int i = 0; i < _doneTokens.Length; i++)
            if (_donePlayers[i] == playerId && _doneTokens[i] == token) return 1;
        return 0;
    }

    private void Add(VRCPlayerApi caller, int token, VRCUrl main, VRCUrl alt, string title)
    {
        if (!InCharge()) return; // Same token will be retried after an ownership change.
        int result = Lookup(caller.playerId, token);
        if (result == 0)
        {
            if (VRCUrl.IsNullOrEmpty(main) || IsPlaceholder(main) || alt == null ||
                IncompleteLink(main) || IncompleteLink(alt)) result = -2;
            else if ((tv.IsLocked && !tv._IsAuthorized(caller)) ||
                !tv._CheckDomainWhitelist(main.Get(), alt.Get())) result = -1;
            else if (_count < Capacity)
            {
                SetEntry(_count, caller, token, main, alt, title);
                result = ++_count;
                Publish();
            }
        }
        // A synced token is the positive acknowledgement. Re-send it if the first update was lost.
        if (caller.isLocal) Receipt(token, result);
        else if (result > 0) RequestSerialization();
        else SendCustomNetworkEvent(NetworkEventTarget.All, nameof(QueueReceipt), caller.playerId, token, result);
    }

    private void SetEntry(int i, VRCPlayerApi caller, int token, VRCUrl main, VRCUrl alt, string title)
    {
        _ids[i] = ++_serial;
        _tokens[i] = token;
        _authors[i] = caller.playerId;
        _names[i] = caller.displayName;
        _main[i] = main;
        _alt[i] = alt;
        _titles[i] = title;
        _titleFailures[i] = 0;
        _retryAt[i] = 0f;
    }

    [NetworkCallable]
    public void QueueReceipt(int playerId, int token, int position)
    {
        if (localPlayer.playerId == playerId && NetworkCalling.CallingPlayer == Owner && position <= 0)
            Receipt(token, position);
    }

    private void Receipt(int token, int position)
    {
        if (token == 0 || token != _pending) return;
        _pending = 0;
        if (position <= 0)
        {
            Message(position == 0 ? "播放队列已满" : position == -2 ? "链接不完整，请补全后重试" : "当前无权提交此链接");
            return;
        }
        // Never erase a new edit that was entered while the previous request was in flight.
        if ((VRCUrl.IsNullOrEmpty(mainInput.GetUrl()) ? "" : mainInput.GetUrl().Get()) == _sentInput &&
            AlternateUrl().Get() == _sentAlt.Get() &&
            titleInput.text == _sentTitle)
        {
            mainInput.SetUrl(prefix);
            altInput.SetUrl(VRCUrl.Empty);
            titleInput.text = "";
            controls.UpdateUrlInput();
        }
        if (position > 1) Message("已加入播放队列  ·  前面还有 " + (position - 1) + " 项");
    }

    private void CheckReceipt()
    {
        if (_pending == 0 || !hasLocalPlayer) return;
        int position = Lookup(localPlayer.playerId, _pending);
        if (position > 0) Receipt(_pending, position);
        else if (Time.time >= _retrySubmitAt && _attempt < 3)
        {
            if (_attempt == 1) SendSubmission();
            else
            {
                _attempt = 3;
                Message("点播确认超时，已保留输入，请重试");
            }
        }
    }

    private void Message(string text)
    {
        info.text = _message = text;
        _until = Time.time + 2.5f;
        SendCustomEventDelayedSeconds(nameof(_RestoreInfo), 2.6f);
    }

    public void _RestoreInfo()
    {
        if (Time.time < _until) return;
        if (info.text == _message)
        {
            string status = PlaybackStatus();
            if (status != "")
            {
                info.text = status;
                return;
            }
            controls.UpdateInfo();
        }
        _ShowSubmitter();
    }

    private string PlaybackStatus()
    {
        if (_stopped) return "暂无播放";
        if (tv.IsLoadingMedia) return "正在加载…";
        if (tv.errorState == TVErrorState.FAILED) return "播放失败";
        if (tv.errorState == TVErrorState.RETRY) return "正在重试…";
        if (tv.errorState == TVErrorState.BLOCKED) return "播放受限";
        if (tv.IsStopped || tv.IsEnded) return "暂无播放";
        return "";
    }

    public void _ShowSubmitter()
    {
        // A delayed ProTV refresh can write the previous title after Stop or End.
        // Only replace a title we recognize, never another message or a decoder error.
        string title = tv.title;
        string shown = info.text;
        bool direct = string.IsNullOrWhiteSpace(title) && Matches() && !IsGateway(_main[0].Get());
        // MediaControls writes the domain when ProTV has no title.
        if (shown != title && shown != _displayedTitle && !(direct && shown == tv._GetUrlDomain())) return;
        string status = PlaybackStatus();
        if (status != "")
        {
            info.text = status;
            return;
        }
        if (direct)
        {
            if (shown == _displayedTitle) return;
            title = string.IsNullOrWhiteSpace(_titles[0]) ? LinkLabel(_main[0].Get()) : _titles[0];
        }
        else if (string.IsNullOrEmpty(title) || shown != title || !Matches()) return;
        info.text = _displayedTitle = "[" + _names[0] + "] " + title;
    }

    private bool Allowed(VRCPlayerApi player, int index)
    {
        if (player.playerId == _authors[index] && player.displayName == _names[index]) return true;
        return Utilities.IsValid(Networking.InstanceOwner) ? player.isInstanceOwner : player.isMaster;
    }

    public void _Skip()
    {
        if (_active == 0 || _count == 0 || _ids[0] != _active || (!Matches() && !_stopped)) return;
        if (!Allowed(localPlayer, 0))
        {
            Message("仅点播人或房主可跳过");
            return;
        }
        RequestDeletion(_active);
    }

    public void _RemoveCurrent() => SelectRow(0);
    public void _RemoveFirst() => SelectRow(1);
    public void _RemoveSecond() => SelectRow(2);

    private void SelectRow(int row)
    {
        int id = _visible[row];
        if (id != 0) RequestDeletion(id);
    }

    private void RequestDeletion(int id)
    {
        if (IsOwner) Remove(localPlayer, id);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestRemove), id);
    }

    [NetworkCallable]
    public void RequestRemove(int id)
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (IsOwner && Utilities.IsValid(caller)) Remove(caller, id);
    }

    private void Remove(VRCPlayerApi caller, int id)
    {
        if (!InCharge()) return;
        for (int i = 0; i < _count; i++)
        {
            if (_ids[i] != id) continue;
            if (!Allowed(caller, i)) return;
            bool stop = id == _active;
            Drop(i);
            if (stop)
            {
                tv._Stop();
                if (!tv.IsStopped && !tv.IsLoadingMedia) tv._Stop(); // First stop may only abort a load.
            }
            Publish(stop);
            return;
        }
    }

    private void CopyEntry(int from, int to)
    {
        _ids[to] = _ids[from];
        _tokens[to] = _tokens[from];
        _main[to] = _main[from];
        _alt[to] = _alt[from];
        _titles[to] = _titles[from];
        _titleFailures[to] = _titleFailures[from];
        _retryAt[to] = _retryAt[from];
        _authors[to] = _authors[from];
        _names[to] = _names[from];
    }

    private void Drop(int index)
    {
        _donePlayers[_doneCursor] = _authors[index];
        _doneTokens[_doneCursor] = _tokens[index];
        _doneCursor = (_doneCursor + 1) % _doneTokens.Length;
        if (_ids[index] == _active)
        {
            _active = _revision = _failed = 0;
            _stopped = false;
            _mismatchSince = 0f;
        }
        _count--;
        for (int i = index; i < _count; i++) CopyEntry(i + 1, i);
        _ids[_count] = _authors[_count] = _tokens[_count] = 0;
        _main[_count] = _alt[_count] = VRCUrl.Empty;
        _names[_count] = _titles[_count] = "";
        _titleFailures[_count] = 0;
        _retryAt[_count] = 0f;
    }

    private bool InCharge()
    {
        return IsOwner && IsTVOwner && tv.isReady && Time.time >= _settleUntil;
    }

    private int Revision()
    {
        // ProTV increments this counter even for a repeat of the very same URL.
        return (int)tv.GetProgramVariable("urlRevision");
    }

    private bool Matches()
    {
        return _active != 0 && _count > 0 && _ids[0] == _active && _revision == Revision() &&
            _main[0].Get() == tv.urlMain.Get();
    }

    public override void _TvMediaChange() => TrackDirectPlayback();

    // Native MediaControls can start a URL without calling _Submit. Register the load
    // already accepted by ProTV without requesting another load or consuming a queued request.
    private void TrackDirectPlayback()
    {
        if (!InCharge() || Matches() || tv.IsInitialAutoplay || VRCUrl.IsNullOrEmpty(tv.urlMain) ||
            IsGateway(tv.urlMain.Get()) || tv.addedBy != localPlayer.displayName) return;
        int revision = Revision();
        if (revision <= 0 || revision <= _revision || !tv.CanPlayMedia ||
            !tv._CheckDomainWhitelist(tv.urlMain.Get(), tv.urlAlt.Get())) return;
        // A native load may have interrupted a submitted item. Keep that request
        // first in line. Only a previous native load (token zero) can be replaced.
        if (_active == 0 || _tokens[0] != 0)
        {
            if (_count >= Capacity) return;
            for (int i = _count; i > 0; i--) CopyEntry(i - 1, i);
            _count++;
        }
        VRCUrl alt = tv.urlAlt.Get() == tv.urlMain.Get() ? VRCUrl.Empty : tv.urlAlt;
        SetEntry(0, localPlayer, 0, tv.urlMain, alt, Caption(tv.title));
        _active = _ids[0];
        _revision = revision;
        _stopped = false;
        _failed = 0;
        _mismatchSince = 0f;
        Publish();
    }

    private void StartHead()
    {
        _active = _ids[0];
        _revision = Revision() + 1;
        _failed = 0;
        _stopped = false;
        _mismatchSince = 0f;
        tv._ChangeMedia(_main[0], _alt[0], _titles[0], _names[0]);
    }

    private void Publish(bool ended = false)
    {
        if (_active == 0 && _count > 0 && InCharge() && tv.CanPlayMedia && !tv.IsLoadingMedia &&
            (ended || tv.IsStopped || tv.IsEnded || tv.errorState == TVErrorState.FAILED))
            StartHead();
        RequestSerialization();
        Draw();
    }

    public override void _TvMediaEnd()
    {
        if (!InCharge() || _count == 0 || _stopped || _failed != 0 || tv.IsLoadingMedia) return;
        if (_active != 0 && !Matches()) return;
        if (_active != 0) Drop(0);
        Publish(true);
    }

    public override void _TvVideoPlayerError()
    {
        if (!InCharge() || _stopped || !Matches() || tv.errorState != TVErrorState.FAILED || tv.IsLoadingMedia) return;
        BeginFailure();
    }

    private void BeginFailure()
    {
        if (_failed == _active) return;
        _failed = _active;
        _failedAt = Networking.GetServerTimeInMilliseconds();
        RequestSerialization();
        Draw();
        SendCustomEventDelayedSeconds(nameof(_AfterFailure), 3.1f);
    }

    public void _AfterFailure()
    {
        // Reload reuses the current URL revision. Keep its request until we can advance.
        if (_count < 2 || !InCharge() || _stopped || _failed == 0 || _failed != _active || !Matches() ||
            tv.IsLoadingMedia || Networking.GetServerTimeInMilliseconds() - _failedAt < 3000) return;
        if (Recovered()) return;
        Drop(0);
        Publish(true);
    }

    public override void _TvMediaReady()
    {
        ClearInterruption();
        _TvTitleChange();
        SyncCurrentTitle();
    }

    private void SyncCurrentTitle()
    {
        if (!InCharge() || !Matches() || tv.IsLoadingMedia || tv.IsStopped || tv.IsEnded ||
            !string.IsNullOrWhiteSpace(tv.title) || string.IsNullOrWhiteSpace(_titles[0])) return;
        // Update ProTV's title callback and sync data without restarting the decoder.
        tv.SetProgramVariable(nameof(TVManager.title), _titles[0]);
        tv.OWNER_RequestSyncData();
    }

    public override void _TvTitleChange()
    {
        if (InCharge() && Matches() && !string.IsNullOrWhiteSpace(tv.title) && _titles[0] != tv.title)
        {
            _titles[0] = Caption(tv.title);
            RequestSerialization();
        }
        Draw();
    }

    private bool Recovered()
    {
        return tv.errorState == TVErrorState.NONE && !tv.IsStopped && !tv.IsEnded &&
            tv.ActiveManager != null && tv.ActiveManager.videoPlayer != null && tv.ActiveManager.videoPlayer.IsReady;
    }

    private void ClearInterruption()
    {
        if ((!_stopped && _failed == 0) || !InCharge() || !Matches() || tv.errorState != TVErrorState.NONE) return;
        _failed = 0;
        _stopped = false;
        RequestSerialization();
    }

    // ProTV can still be in WAITING during _TvMediaReady.
    public override void _TvPlay()
    {
        ClearInterruption();
        SyncCurrentTitle();
        Draw();
        // MediaControls may refresh the domain after this plugin's play callback.
        SendCustomEventDelayedFrames(nameof(_ShowSubmitter), 1);
    }
    public override void _TvPause()
    {
        // OnDisable also broadcasts a pause while ClientSim is tearing down networking.
        if (!tv.isActiveAndEnabled) return;
        SyncCurrentTitle();
        Draw();
    }
    public override void _TvStop() => RecordStop();
    public override void _TvLoadingAbort() => RecordStop();

    private void RecordStop()
    {
        if (!tv.isActiveAndEnabled) return;
        if (InCharge() && _active != 0 && !_stopped)
        {
            _stopped = true;
            _failed = 0;
            RequestSerialization();
        }
        Draw();
    }

    public void _Play()
    {
        if (!_stopped || _count == 0 || !InCharge() || tv.IsLoadingMedia || !tv.CanPlayMedia)
        {
            tv._Play();
            return;
        }
        StartHead();
        Publish();
    }

    public override void _TvLoading()
    {
        // A manual reload starts a fresh attempt, including a fresh grace period if it fails.
        if (_failed != 0) ClearInterruption();
        Draw();
    }
    public override void _TvReady() => _ResumeQueue();
    public override void _TvUnLock() => _ResumeQueue();
    public override void _TvOwnerChange() => WaitForOwner();

    public override void OnDeserialization()
    {
        CheckReceipt();
        Draw();
        SyncCurrentTitle();
    }
    public override void OnPlayerJoined(VRCPlayerApi player) => Draw();
    public override void OnPlayerLeft(VRCPlayerApi player) => SendCustomEventDelayedFrames(nameof(_RefreshPanel), 2);
    public override void OnMasterTransferred(VRCPlayerApi newMaster) => Draw();

    public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
    {
        return requestingPlayer == requestedOwner && Networking.IsOwner(requestedOwner, tv.gameObject);
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player) => WaitForOwner();

    private void WaitForOwner()
    {
        _settleUntil = Time.time + 1f;
        _mismatchSince = 0f;
        // Keep any in-flight item's ID until its own callback, even across a handoff.
        for (int i = 0; i < Capacity; i++) _retryAt[i] = 0f;
    }

    public void _Tick()
    {
        SendCustomEventDelayedSeconds(nameof(_Tick), .5f);
        if (!hasLocalPlayer) return;
        if (driveStage && stage != null && tv.isReady) SyncStage();
        if (stage != null && (driveStage || (secondRoom != null && secondRoom.stage != null))) ScheduleDownloads();
        if (!tv.isReady) return;
        CheckReceipt();
        if (IsTVOwner && Time.time >= _settleUntil)
        {
            if (!IsOwner)
            {
                if (Networking.IsNetworkSettled)
                {
                    _settleUntil = Time.time + 2f;
                    Networking.SetOwner(localPlayer, gameObject);
                }
            }
            else
            {
                // MediaChange may have arrived before the queue ownership transfer settled.
                if ((_active == 0 || Revision() > _revision) && !tv.IsLoadingMedia && !tv.IsStopped && !tv.IsEnded &&
                    tv.errorState == TVErrorState.NONE) TrackDirectPlayback();
                if (_count > 0) _ResumeQueue();
            }
        }
    }

    public void _ResumeQueue()
    {
        if (!InCharge() || _count == 0 || tv.IsLoadingMedia || _stopped) return;
        bool failed = tv.errorState == TVErrorState.FAILED;
        if (_active == 0)
        {
            if (tv.CanPlayMedia && (tv.IsStopped || tv.IsEnded || failed)) Publish();
            return;
        }
        if (!Matches())
        {
            // TV and queue are serialized separately. Do not consume a different item's end event.
            if (_mismatchSince == 0f) _mismatchSince = Time.time;
            if (Time.time - _mismatchSince >= 2f && (tv.IsEnded || tv.IsStopped || failed) && tv.CanPlayMedia)
            {
                StartHead();
                Publish();
            }
            return;
        }
        _mismatchSince = 0f;
        if (failed || (_failed == _active && !Recovered()))
        {
            if (_failed != _active) BeginFailure();
            else _AfterFailure();
        }
        else if (tv.IsEnded) _TvMediaEnd();
        else if (!tv.IsStopped)
        {
            if (_failed != 0)
            {
                ClearInterruption();
                Draw();
            }
            if (_titles[0] == "" && stage != null && !VRCUrl.IsNullOrEmpty(tv.url))
            {
                int errors = stage._TitleErrors(tv.url.Get());
                if (_titleFailures[0] != errors)
                {
                    _titleFailures[0] = errors;
                    RequestSerialization();
                    Draw();
                }
            }
            if (string.IsNullOrWhiteSpace(tv.title)) SyncCurrentTitle();
            else if (_titles[0] == "") _TvTitleChange();
        }
    }

    // A project with a custom display controller may supply its own stage updates.
    private void SyncStage()
    {
        bool ready = !tv.IsStopped && !tv.IsEnded && !tv.IsLoadingMedia &&
            tv.errorState == TVErrorState.NONE && !VRCUrl.IsNullOrEmpty(tv.url) &&
            tv.ActiveManager != null && tv.ActiveManager.videoPlayer != null &&
            tv.ActiveManager.videoPlayer.IsReady;
        string url = ready ? tv.url.Get() : "";
        int revision = ready ? (int)tv.GetProgramVariable("urlRevision") : 0;
        if (_stageUrl != url || _stageRevision != revision)
        {
            if (ready && _stageUrl == url) stage.SetExternalUrl(VRCUrl.Empty);
            _stageRevision = revision;
            _stageUrl = url;
            bool useStage = url.StartsWith(stage.apiDomain + "/");
            stage.SetExternalUrl(useStage ? tv.url : VRCUrl.Empty);
            if (!useStage && stage.danmakuOverlay != null) stage.danmakuOverlay.ClearDanmaku();
        }
        if (!ready || !string.IsNullOrEmpty(tv.title) || !IsTVOwner) return;
        string title = Caption(stage.GetMediaTitle(url));
        if (title == "") return;
        tv.SetProgramVariable(nameof(TVManager.title), title);
        tv.OWNER_RequestSyncData();
    }

    public void ToggleDanmaku()
    {
        if (stage == null || stage.danmakuOverlay == null) return;
        stage.danmakuOverlay.ToggleDanmaku();
        if (danmakuLabel != null)
            danmakuLabel.text = stage.danmakuOverlay.enableDanmaku ? "弹幕 开" : "弹幕 关";
    }

    // VRChat has separate per-client limits for text and images. Both rooms share these clocks.
    private void ScheduleDownloads()
    {
        if (Time.time >= _nextCover)
        {
            bool paired = secondRoom != null && secondRoom.stage != null;
            SleepMusicLyricsController first = paired && _coverSecond ? secondRoom.stage : stage;
            SleepMusicLyricsController second = !paired ? null : (_coverSecond ? stage : secondRoom.stage);
            if (first._DispatchCover() || (second != null && second._DispatchCover()))
            {
                _nextCover = Time.time + 5.1f;
                _coverSecond = !_coverSecond;
            }
        }
        if (Time.time < _nextText) return;
        int here = _DownloadPriority();
        int there = secondRoom != null && secondRoom.stage != null ? secondRoom._DownloadPriority() : 0;
        if (here == 0 && there == 0) return;
        bool next = here == 0 || (there > 0 && (there < here || (here == there && _preferSecond)));
        if (next) secondRoom._DispatchText(there);
        else _DispatchText(here);
        _preferSecond = !next;
        _nextText = Time.time + 5.1f;
    }

    private int _candidate;
    public int _DownloadPriority()
    {
        if (!init || !tv.isReady || stage == null) return 0;
        bool current = InCharge() && !_stopped && Matches() && !tv.IsLoadingMedia && !tv.IsStopped &&
            !tv.IsEnded && _titles[0] == "" && IsGateway(_main[0].Get());
        int task = stage._TextPriority(current);
        // 1 music, 2 current video title, 3 upcoming titles, 4 comments only.
        if (task == 1 || task == 2) return task;
        if (InCharge() && _fetching == 0 && !VRCUrl.IsNullOrEmpty(prefix))
        {
            // Only prefetch the next two waiting titles. The stage owns the active download.
            int first = _active == 0 ? 0 : 1;
            int end = Mathf.Min(first + 2, _count);
            for (int i = first; i < end; i++)
            {
                if (_titles[i] != "" || _titleFailures[i] >= MaxTitleAttempts ||
                    Time.time < _retryAt[i] || !IsGateway(_main[i].Get())) continue;
                _candidate = i;
                return 3;
            }
        }
        return task;
    }

    public void _DispatchText(int priority)
    {
        if (priority != 3)
        {
            stage._DispatchStageText();
            return;
        }
        if (!InCharge() || _fetching != 0 || _candidate >= _count) return;
        _fetching = _ids[_candidate];
        _fetchUrl = _main[_candidate].Get();
        VRCStringDownloader.LoadUrl(_main[_candidate], (IUdonEventReceiver)this);
    }

    private string Caption(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        text = text.Trim().Replace("\r", " ").Replace("\n", " ");
        return text.Length > 160 ? text.Substring(0, 159) + "…" : text;
    }

    private string LinkLabel(string url)
    {
        // Keep the filename or ID visible when several items share a long URL prefix.
        return url.Length <= 60 ? url : url.Substring(0, 32) + "…" + url.Substring(url.Length - 27);
    }

    private string ReadTitle(string json)
    {
        if (!VRCJson.TryDeserializeFromJson(json, out DataToken root) ||
            root.TokenType != TokenType.DataDictionary) return "";
        DataDictionary record = root.DataDictionary;
        if (record.TryGetValue("title", TokenType.String, out DataToken video)) return Caption(video.String);
        if (!record.TryGetValue("data", TokenType.DataDictionary, out DataToken data) ||
            !data.DataDictionary.TryGetValue("song_name", TokenType.String, out DataToken song)) return "";
        string name = song.String;
        if (data.DataDictionary.TryGetValue("singer", TokenType.String, out DataToken artist) &&
            !string.IsNullOrWhiteSpace(artist.String)) name += " — " + artist.String;
        return Caption(name);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (_fetching != 0 && _fetchUrl == result.Url.Get()) FinishTitle(ReadTitle(result.Result), false);
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (_fetching == 0 || _fetchUrl != result.Url.Get()) return;
        int code = result.ErrorCode;
        FinishTitle("", code <= 0 || code == 408 || code == 429 || code >= 500);
    }

    private void FinishTitle(string title, bool retry)
    {
        int id = _fetching;
        _fetching = 0;
        if (!InCharge()) return;
        if (id == _active)
        {
            // The prefetch completed after this item moved to the front.
            if (title == "" || !Matches() || _titles[0] != "" || _main[0].Get() != _fetchUrl) return;
            _titles[0] = title;
            SyncCurrentTitle();
            RequestSerialization();
            Draw();
            return;
        }
        for (int i = 0; i < _count; i++)
        {
            if (_ids[i] != id || _titles[i] != "" || _main[i].Get() != _fetchUrl) continue;
            if (title != "") _titles[i] = title;
            else
            {
                _titleFailures[i] = retry ? _titleFailures[i] + 1 : MaxTitleAttempts;
                if (_titleFailures[i] < MaxTitleAttempts)
                {
                    float delay = 6f * _titleFailures[i];
                    _retryAt[i] = Time.time + delay;
                }
            }
            RequestSerialization();
            break;
        }
        Draw();
    }

    public void _PreviousPage() { _page--; Draw(); }
    public void _NextPage() { _page++; Draw(); }
    public void _RefreshPanel() => Draw();

    private void Draw()
    {
        if (!hasLocalPlayer) return;
        _ShowSubmitter();
        int head = _active == 0 ? 0 : 1;
        int pages = Mathf.Max(1, (_count - head + 1) / 2);
        _page = Mathf.Clamp(_page, 0, pages - 1);
        pageLabel.text = (_page + 1) + " / " + pages;
        countLabel.text = _count + " 项";
        previous.interactable = _page > 0;
        next.interactable = _page + 1 < pages;
        empty.SetActive(_count == 0);
        for (int row = 0; row < 3; row++)
        {
            int i = row == 0 ? head - 1 : head + 2 * _page + row - 1;
            bool show = i >= 0 && i < _count;
            _visible[row] = show ? _ids[i] : 0;
            numbers[row].transform.parent.gameObject.SetActive(show);
            if (!show) continue;
            string status = "播放中";
            if (_stopped) status = "已停止";
            else if (_failed == _active && _failed != 0) status = "播放失败";
            else if (tv.IsLoadingMedia || !Matches()) status = "加载中";
            else if (tv.IsStopped) status = "已停止";
            else if (tv.IsPaused) status = "已暂停";
            numbers[row].text = row == 0 ? status : (i - head + 1).ToString("00");
            string title = _titles[i];
            if (string.IsNullOrWhiteSpace(title))
            {
                string url = _main[i].Get();
                bool gateway = IsGateway(url);
                if (stage != null && gateway && _titleFailures[i] < MaxTitleAttempts)
                    title = _titleFailures[i] > 0 ? "正在重试获取标题…" :
                        (i >= head + 2 ? "等待获取标题" : "正在获取标题…");
                else title = LinkLabel(gateway ? url.Substring(prefix.Get().Length) : url);
            }
            else if (title.Length > 42) title = title.Substring(0, 41) + "…";
            titles[row].text = title;
            people[row].text = _names[i];
            remove[row].gameObject.SetActive(Allowed(localPlayer, i));
        }
    }
}
