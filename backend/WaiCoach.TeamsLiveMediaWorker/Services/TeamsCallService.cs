using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;
using Microsoft.Graph.Communications.Calls;
using Microsoft.Graph.Communications.Calls.Media;
using Microsoft.Graph.Communications.Client;
using Microsoft.Graph.Communications.Common.Telemetry;
using Microsoft.Graph.Models;
using Microsoft.Skype.Bots.Media;
using WaiCoach.TeamsLiveMediaWorker.Clients;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class TeamsCallService
{
    private readonly TeamsMediaOptions _media;
    private readonly MicrosoftGraphOptions _graph;
    private readonly WaiCoachApiClient _api;
    private readonly TeamsMediaService _mediaService;
    private readonly GraphNotificationJwtValidator _jwtValidator;
    private readonly ILogger<TeamsCallService> _logger;
    private readonly object _gate = new();
    private ICommunicationsClient? _client;
    private ICall? _call;
    private Guid _activeMeetingId;
    private Guid _lastJoinMeetingId;
    private bool _mediaClientReady;
    private bool _joinInProgress;
    private bool _joinFinished;
    private string? _lastCallState;
    private string? _lastCallId;
    private string? _lastTerminateReason;
    private int _hadHumanParticipant;
    private int _hangingUp;
    private int _hangUpAfterEmpty;
    private int _rosterWatchGeneration;
    private TaskCompletionSource<bool> _joinOutcome = NewJoinOutcomeSource();
    private TaskCompletionSource<bool> _learnerPresent = NewJoinOutcomeSource();

    public TeamsCallService(
        IOptions<TeamsMediaOptions> media,
        IOptions<MicrosoftGraphOptions> graph,
        WaiCoachApiClient api,
        TeamsMediaService mediaService,
        GraphNotificationJwtValidator jwtValidator,
        ILogger<TeamsCallService> logger)
    {
        _media = media.Value;
        _graph = graph.Value;
        _api = api;
        _mediaService = mediaService;
        _jwtValidator = jwtValidator;
        _logger = logger;
    }

    public ICommunicationsClient? Client
    {
        get
        {
            lock (_gate)
            {
                return _client;
            }
        }
    }

    public event Action? CallDisconnected;

    public Guid? ActiveMeetingId
    {
        get
        {
            lock (_gate)
            {
                return _activeMeetingId == Guid.Empty ? null : _activeMeetingId;
            }
        }
    }

    public Guid? LastJoinMeetingId
    {
        get
        {
            lock (_gate)
            {
                return _lastJoinMeetingId == Guid.Empty ? null : _lastJoinMeetingId;
            }
        }
    }

    public bool IsMediaClientReady
    {
        get
        {
            lock (_gate)
            {
                return _mediaClientReady;
            }
        }
    }

    public bool IsCallEstablished
    {
        get
        {
            lock (_gate)
            {
                var state = _call?.Resource?.State;
                if (_call is null || state is CallState.Terminated or CallState.Terminating)
                {
                    return false;
                }

                return state == CallState.Established
                    || (_joinOutcome.Task.IsCompletedSuccessfully && _joinOutcome.Task.Result);
            }
        }
    }

    public bool IsJoinInProgress
    {
        get { lock (_gate) { return _joinInProgress; } }
    }

    public bool IsJoinFinished
    {
        get { lock (_gate) { return _joinFinished; } }
    }

    public string? LastCallState
    {
        get { lock (_gate) { return _lastCallState; } }
    }

    public string? LastCallId
    {
        get { lock (_gate) { return _lastCallId; } }
    }

    public string? LastTerminateReason
    {
        get { lock (_gate) { return _lastTerminateReason; } }
    }

    public void BeginJoin(Guid meetingId)
    {
        lock (_gate)
        {
            _lastJoinMeetingId = meetingId;
            _activeMeetingId = meetingId;
            _joinInProgress = true;
            _joinFinished = false;
            _lastCallState = "queued";
            _lastCallId = null;
            _lastTerminateReason = null;
            _hadHumanParticipant = 0;
            _hangingUp = 0;
            _hangUpAfterEmpty = 0;
            Interlocked.Increment(ref _rosterWatchGeneration);
            _joinOutcome = NewJoinOutcomeSource();
            _learnerPresent = NewJoinOutcomeSource();
        }
    }

    public void EnsureInitialized() => InitializeClient();

    public bool IsLiveMediaConfigured =>
        _media.EnableLiveTeamsMedia
        && !string.IsNullOrWhiteSpace(_media.CertificateThumbprint)
        && !string.IsNullOrWhiteSpace(_media.ServiceFqdn)
        && !string.IsNullOrWhiteSpace(_media.NotificationUrl)
        && !string.IsNullOrWhiteSpace(_graph.ClientId)
        && !string.IsNullOrWhiteSpace(_graph.ClientSecret)
        && !string.IsNullOrWhiteSpace(_graph.TenantId);

    public object DescribeLiveMediaConfig() => new
    {
        configured = IsLiveMediaConfigured,
        enableLive = _media.EnableLiveTeamsMedia,
        hasThumbprint = !string.IsNullOrWhiteSpace(_media.CertificateThumbprint),
        hasFqdn = !string.IsNullOrWhiteSpace(_media.ServiceFqdn),
        hasNotify = !string.IsNullOrWhiteSpace(_media.NotificationUrl),
        hasClientId = !string.IsNullOrWhiteSpace(_graph.ClientId),
        hasSecret = !string.IsNullOrWhiteSpace(_graph.ClientSecret),
        hasTenant = !string.IsNullOrWhiteSpace(_graph.TenantId)
    };

    public void LogIncompleteLiveMediaConfig()
    {
        _logger.LogWarning(
            "EnableLiveTeamsMedia is true but live media is incomplete. Thumbprint={HasThumb} FQDN={HasFqdn} NotificationUrl={HasNotify} GraphClientId={HasClient} GraphSecret={HasSecret} GraphTenant={HasTenant}. Copy appsettings.Development.local.json into the worker folder on the VM and restart.",
            !string.IsNullOrWhiteSpace(_media.CertificateThumbprint),
            !string.IsNullOrWhiteSpace(_media.ServiceFqdn),
            !string.IsNullOrWhiteSpace(_media.NotificationUrl),
            !string.IsNullOrWhiteSpace(_graph.ClientId),
            !string.IsNullOrWhiteSpace(_graph.ClientSecret),
            !string.IsNullOrWhiteSpace(_graph.TenantId));
    }

    public async Task TryJoinAndAttachAsync(
        Guid? meetingId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_media.EnableLiveTeamsMedia)
        {
            _logger.LogInformation(
                "Live Teams media is off. Set EnableLiveTeamsMedia=true (or TeamsMedia__EnableLiveTeamsMedia=true) plus certificate, FQDN, NotificationUrl, and media ports on a Windows x64 host. Existing 1:1 Call learner / Add AI paths are unchanged.");
            return;
        }

        if (!IsLiveMediaConfigured)
        {
            _logger.LogWarning(
                "EnableLiveTeamsMedia is true but live media is incomplete. Thumbprint={HasThumb} FQDN={HasFqdn} NotificationUrl={HasNotify} GraphClientId={HasClient} GraphSecret={HasSecret} GraphTenant={HasTenant}. Copy appsettings.Development.local.json onto the VM and restart the worker.",
                !string.IsNullOrWhiteSpace(_media.CertificateThumbprint),
                !string.IsNullOrWhiteSpace(_media.ServiceFqdn),
                !string.IsNullOrWhiteSpace(_media.NotificationUrl),
                !string.IsNullOrWhiteSpace(_graph.ClientId),
                !string.IsNullOrWhiteSpace(_graph.ClientSecret),
                !string.IsNullOrWhiteSpace(_graph.TenantId));
            return;
        }

        var id = meetingId is Guid value && value != Guid.Empty ? value : _media.TestMeetingId;
        if (id == Guid.Empty)
        {
            _logger.LogWarning("No meeting id. Click Join live or set TeamsMedia:TestMeetingId.");
            return;
        }

        if (!IsJoinInProgress || LastJoinMeetingId != id)
        {
            BeginJoin(id);
        }

        try
        {
            InitializeClient();
            LogCertificateDiagnostics();
            var meeting = await _api.GetMeetingAsync(id, cancellationToken);
            if (meeting is null || !TeamsJoinUrlParser.TryParse(meeting.JoinUrl, out var join))
            {
                _logger.LogWarning("Meeting {MeetingId} has no parseable Teams join URL.", id);
                return;
            }

            if (string.IsNullOrWhiteSpace(join.OrganizerId))
            {
                _logger.LogWarning(
                    "Meeting {MeetingId} join URL is missing the organizer id (Oid). The bot cannot join.",
                    id);
                return;
            }

            var tenantId = FirstNonEmpty(join.TenantId, _graph.TenantId);
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                _logger.LogWarning("Meeting {MeetingId} join is missing a tenant id.", id);
                return;
            }

            ResetJoinOutcome();
            lock (_gate)
            {
                _activeMeetingId = id;
                _lastJoinMeetingId = id;
                _lastCallState = "joining";
            }
            var chatInfo = new ChatInfo
            {
                ThreadId = join.ThreadId,
                MessageId = join.MessageId
            };
            var meetingInfo = CreateOrganizerMeetingInfo(join.OrganizerId, tenantId);
            _logger.LogInformation(
                "Joining Teams meeting {MeetingId} thread={ThreadId} organizer={OrganizerId} tenant={TenantId} notify={NotifyUrl}.",
                id,
                join.ThreadId,
                join.OrganizerId,
                tenantId,
                _media.NotificationUrl);

            var mediaSession = CreateMediaSession(out var receiveVideo, out var sendVideo);
            var joinParams = new JoinMeetingParameters(chatInfo, meetingInfo, mediaSession)
            {
                TenantId = tenantId
            };

            _call = await _client!.Calls().AddAsync(joinParams, Guid.NewGuid()).ConfigureAwait(false);
            lock (_gate)
            {
                _lastCallId = _call.Id;
            }
            SubscribeCall(_call);
            var local = _call.GetLocalMediaSession();
            var sockets = local.VideoSockets?.ToList() ?? [];
            IVideoSocket? receiveSocket = null;
            IVideoSocket? sendSocket = null;
            if (receiveVideo && sendVideo && sockets.Count >= 2)
            {
                receiveSocket = sockets[0];
                sendSocket = sockets[1];
            }
            else if (receiveVideo)
            {
                receiveSocket = sockets.ElementAtOrDefault(0) ?? local.VideoSocket;
            }
            else if (sendVideo)
            {
                sendSocket = sockets.ElementAtOrDefault(0) ?? local.VideoSocket;
            }

            _mediaService.Attach(local.AudioSocket, receiveSocket, sendSocket);
            var established = await WaitUntilEstablishedAsync(TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
            var call = _call;
            var state = call?.Resource?.State;
            if (state != CallState.Established && !established)
            {
                _logger.LogWarning(
                    "Teams call {CallId} for meeting {MeetingId} did not establish (state={State}). {Reason}",
                    call?.Id,
                    id,
                    state,
                    string.IsNullOrWhiteSpace(_lastTerminateReason)
                        ? $"Graph notifications were accepted at {_media.NotificationUrl}; the call ended before Established."
                        : _lastTerminateReason);
                _mediaService.Attach(null);
                return;
            }

            _logger.LogInformation(
                "Teams call connected as Graph call {CallId} for meeting {MeetingId}. state={State}",
                call?.Id,
                id,
                state);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Could not join live Teams media. Typical causes: not Windows x64, missing cert, media ports blocked, or NotificationUrl unreachable. Existing Call learner still uses service-hosted media.");
            lock (_gate)
            {
                _activeMeetingId = Guid.Empty;
            }
            _mediaService.Attach(null);
        }
        finally
        {
            MarkJoinFinished();
        }
    }

    public async Task<HttpResponseMessage> ProcessNotificationAsync(HttpRequestMessage request)
    {
        var client = Client;
        if (client is null)
        {
            return new HttpResponseMessage(HttpStatusCode.OK);
        }

        return await client.ProcessNotificationAsync(request).ConfigureAwait(false);
    }

    /// <summary>
    /// Hangs up only when the current or most recent Teams call belongs to <paramref name="meetingId"/>.
    /// Used when the web app completes a meeting, so the coach leaves the Teams meeting too without
    /// touching a call that is joining a different meeting.
    /// </summary>
    public async Task<bool> HangUpForMeetingAsync(Guid meetingId)
    {
        lock (_gate)
        {
            if (_activeMeetingId != meetingId && _lastJoinMeetingId != meetingId)
            {
                return false;
            }
        }

        await HangUpAsync().ConfigureAwait(false);
        return true;
    }

    public async Task HangUpAsync()
    {
        var call = Interlocked.Exchange(ref _call, null);
        lock (_gate)
        {
            _activeMeetingId = Guid.Empty;
        }
        if (call is null)
        {
            _mediaService.Detach();
            return;
        }

        try
        {
            await call.DeleteAsync().ConfigureAwait(false);
            _logger.LogInformation("Call disconnected: hang-up requested for {CallId}.", call.Id);
        }
        catch (Exception ex)
        {
            _logger.LogInformation(
                "Hang-up skipped for call {CallId}; Graph already ended it ({Message}).",
                call.Id,
                ex.Message);
        }
        finally
        {
            _mediaService.Detach();
            try
            {
                CallDisconnected?.Invoke();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "CallDisconnected handler failed during hang-up.");
            }
        }
    }

    private void InitializeClient()
    {
        lock (_gate)
        {
            if (_client is not null)
            {
                return;
            }

            var graphLogger = new GraphLogger("WaiCoach.TeamsLiveMediaWorker");
            var builder = new CommunicationsClientBuilder("WaiCoach.TeamsLiveMediaWorker", _graph.ClientId, graphLogger);
            var auth = new GraphRequestAuthProvider(_graph, _jwtValidator, graphLogger);
            var serviceFqdn = _media.ServiceFqdn?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(serviceFqdn)
                || !IPAddress.TryParse(_media.InstancePublicIpAddress, out var publicIp))
            {
                throw new InvalidOperationException(
                    "TeamsMedia:ServiceFqdn and TeamsMedia:InstancePublicIpAddress are required before the media platform can start.");
            }

            var instance = new MediaPlatformInstanceSettings
            {
                CertificateThumbprint = _media.CertificateThumbprint,
                InstanceInternalPort = _media.MediaInternalPort,
                InstancePublicPort = _media.MediaPublicPort,
                InstancePublicIPAddress = publicIp,
                ServiceFqdn = serviceFqdn
            };
            if (_media.MediaUdpMinPort > 0
                && _media.MediaUdpMaxPort >= _media.MediaUdpMinPort
                && _media.MediaUdpMinPort != _media.MediaInternalPort)
            {
                instance.MediaPortRange = new PortRange(
                    (uint)_media.MediaUdpMinPort,
                    (uint)_media.MediaUdpMaxPort);
            }

            var mediaPlatform = new MediaPlatformSettings
            {
                ApplicationId = _graph.ClientId,
                MediaPlatformInstanceSettings = instance,
                MediaPlatformLogger = new MediaPlatformTraceLogger(_logger)
            };
            _logger.LogInformation(
                "Media platform instance FQDN={Fqdn} publicIp={PublicIp} mediaTcp={TcpPort} udpRange={UdpMin}-{UdpMax} notify={NotifyUrl}.",
                serviceFqdn,
                publicIp,
                _media.MediaPublicPort,
                _media.MediaUdpMinPort,
                _media.MediaUdpMaxPort,
                _media.NotificationUrl);

            builder.SetAuthenticationProvider(auth);
            builder.SetNotificationUrl(new Uri(_media.NotificationUrl));
            builder.SetMediaPlatformSettings(mediaPlatform);
            builder.SetServiceBaseUrl(new Uri("https://graph.microsoft.com/v1.0"));
            _client = builder.Build();
            _mediaClientReady = true;
            _client.Calls().OnUpdated += (sender, args) =>
            {
                foreach (var call in args.AddedResources)
                {
                    _logger.LogInformation("Teams call collection added {CallId}.", call.Id);
                    SubscribeCall(call);
                }

                foreach (var call in args.RemovedResources)
                {
                    _logger.LogInformation("Call disconnected: Graph removed call {CallId}.", call.Id);
                    if (_call is not null && string.Equals(_call.Id, call.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        HandleCallTerminated(call.Id);
                    }
                }
            };
            _mediaService.VideoReceiveBecameActive += OnVideoReceiveBecameActive;
        }
    }

    private void SubscribeCall(ICall call)
    {
        call.OnUpdated += (_, _) =>
        {
            var state = call.Resource?.State;
            lock (_gate)
            {
                _lastCallState = state?.ToString();
                _lastCallId = call.Id;
            }

            if (state == CallState.Established)
            {
                _logger.LogInformation("Teams call connected (established) {CallId}.", call.Id);
                _joinOutcome.TrySetResult(true);
                SyncIncomingVideoSubscriptions(call);
            }
            else if (state is CallState.Terminated or CallState.Terminating)
            {
                RememberTerminateReason(call);
                _logger.LogInformation(
                    "Call disconnected: state {State} for {CallId}. {Reason}",
                    state,
                    call.Id,
                    _lastTerminateReason ?? "Graph ended the call.");
                _joinOutcome.TrySetResult(false);
                HandleCallTerminated(call.Id);
            }
        };

        if (call.Resource?.State == CallState.Established)
        {
            _joinOutcome.TrySetResult(true);
        }

        try
        {
            call.Participants.OnUpdated += (_, args) =>
            {
                foreach (var participant in args.AddedResources)
                {
                    participant.OnUpdated += (_, _) =>
                    {
                        SyncIncomingVideoSubscriptions(call);
                        MaybeHangUpWhenLearnerLeft(call);
                    };
                }

                SyncIncomingVideoSubscriptions(call);
                MaybeHangUpWhenLearnerLeft(call);
            };

            foreach (var participant in call.Participants)
            {
                participant.OnUpdated += (_, _) =>
                {
                    SyncIncomingVideoSubscriptions(call);
                    MaybeHangUpWhenLearnerLeft(call);
                };
            }

            NoteLearnersFromRoster(call);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not observe Teams participants for incoming video; audio continues.");
        }
    }

    private void MaybeHangUpWhenLearnerLeft(ICall call)
    {
        try
        {
            var roster = new List<VideoParticipant>();
            foreach (var participant in call.Participants)
            {
                roster.Add(ToVideoParticipant(participant, _graph.ClientId));
            }

            var learners = CountConfirmedLearners(roster);
            if (learners > 0)
            {
                NoteLearnerPresent();
                Interlocked.Exchange(ref _hangUpAfterEmpty, 0);
                return;
            }

            if (Volatile.Read(ref _hadHumanParticipant) != 1)
            {
                _logger.LogDebug(
                    "Teams roster has no learner yet for meeting {MeetingId}; keeping the coach in the meeting.",
                    _activeMeetingId);
                return;
            }

            if (call.Resource?.State != CallState.Established)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _hangUpAfterEmpty, 1, 0) != 0)
            {
                return;
            }

            var meetingId = _activeMeetingId;
            var generation = Volatile.Read(ref _rosterWatchGeneration);
            _logger.LogInformation(
                "Learner dropped off the Teams roster for meeting {MeetingId}; waiting before hang-up so a brief Graph flicker does not remove the coach.",
                meetingId);
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(25)).ConfigureAwait(false);
                    if (Volatile.Read(ref _rosterWatchGeneration) != generation
                        || Volatile.Read(ref _hangUpAfterEmpty) != 1
                        || _activeMeetingId != meetingId)
                    {
                        return;
                    }

                    var stillPresent = 0;
                    var current = _call;
                    if (current is not null)
                    {
                        var lateRoster = new List<VideoParticipant>();
                        foreach (var participant in current.Participants)
                        {
                            lateRoster.Add(ToVideoParticipant(participant, _graph.ClientId));
                        }

                        stillPresent = CountConfirmedLearners(lateRoster);
                    }

                    if (stillPresent > 0)
                    {
                        Interlocked.Exchange(ref _hangUpAfterEmpty, 0);
                        return;
                    }

                    if (Interlocked.CompareExchange(ref _hangingUp, 1, 0) != 0)
                    {
                        return;
                    }

                    _logger.LogInformation(
                        "Learner left Teams meeting {MeetingId}; hanging up so feedback can be generated.",
                        meetingId);
                    await HangUpAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Delayed hang-up after an empty roster failed.");
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not inspect the roster after a participant change.");
        }
    }

    /// <summary>
    /// Completes when a real participant is in the meeting, not still in the lobby.
    /// The introduction waits for this so it is not spoken before anyone can hear it.
    /// </summary>
    public Task WaitUntilLearnerPresentAsync(CancellationToken cancellationToken)
    {
        Task task;
        lock (_gate)
        {
            if (_hadHumanParticipant == 1)
            {
                return Task.CompletedTask;
            }

            task = _learnerPresent.Task;
        }

        return task.WaitAsync(cancellationToken);
    }

    private void NoteLearnersFromRoster(ICall call)
    {
        try
        {
            var roster = new List<VideoParticipant>();
            foreach (var participant in call.Participants)
            {
                roster.Add(ToVideoParticipant(participant, _graph.ClientId));
            }

            if (CountConfirmedLearners(roster) > 0)
            {
                NoteLearnerPresent();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not check whether a learner is already in the meeting.");
        }
    }

    private void NoteLearnerPresent()
    {
        TaskCompletionSource<bool> source;
        lock (_gate)
        {
            _hadHumanParticipant = 1;
            source = _learnerPresent;
        }

        source.TrySetResult(true);
    }

    internal static int CountConfirmedLearners(IEnumerable<VideoParticipant> roster)
        => roster.Count(IsConfirmedLearner);

    internal static bool IsConfirmedLearner(VideoParticipant participant)
        => participant.HasUserIdentity
            && !participant.IsBotOrApplication
            && !participant.IsInLobby;

    private void OnVideoReceiveBecameActive()
    {
        var call = _call;
        if (call is not null)
        {
            SyncIncomingVideoSubscriptions(call);
        }
    }

    private void SyncIncomingVideoSubscriptions(ICall call)
    {
        try
        {
            var roster = new List<VideoParticipant>();
            foreach (var participant in call.Participants)
            {
                roster.Add(ToVideoParticipant(participant, _graph.ClientId));
            }

            var change = _mediaService.VideoSubscriptions.Evaluate(roster, _mediaService.IsVideoReceiveActive);
            _mediaService.ApplyVideoSubscription(change);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Incoming video roster sync failed; audio continues.");
        }
    }

    internal static VideoParticipant ToVideoParticipant(IParticipant participant, string? botAppId)
        => ToVideoParticipant(participant.Id, participant.Resource, botAppId);

    internal static VideoParticipant ToVideoParticipant(
        string? participantId,
        Microsoft.Graph.Models.Participant? resource,
        string? botAppId)
    {
        var id = participantId ?? resource?.Id ?? "unknown";
        var identity = resource?.Info?.Identity;
        var applicationId = identity?.Application?.Id;
        var isBot = identity?.Application is not null && identity.User is null
            || (!string.IsNullOrWhiteSpace(botAppId)
                && !string.IsNullOrWhiteSpace(applicationId)
                && string.Equals(applicationId, botAppId, StringComparison.OrdinalIgnoreCase));
        return new VideoParticipant(
            id,
            TryGetVideoMediaSourceId(resource),
            isBot,
            resource?.IsInLobby == true,
            identity?.User is not null);
    }

    internal static uint? TryGetVideoMediaSourceId(Microsoft.Graph.Models.Participant? resource)
    {
        var streams = resource?.MediaStreams;
        if (streams is null)
        {
            return null;
        }

        foreach (var stream in streams)
        {
            if (stream.MediaType != Microsoft.Graph.Models.Modality.Video)
            {
                continue;
            }

            if (stream.Direction is Microsoft.Graph.Models.MediaDirection.ReceiveOnly
                or Microsoft.Graph.Models.MediaDirection.Inactive)
            {
                continue;
            }

            if (uint.TryParse(stream.SourceId, out var sourceId) && sourceId != 0)
            {
                return sourceId;
            }
        }

        return null;
    }

    private void HandleCallTerminated(string? callId)
    {
        RememberTerminateReason(_call);
        _joinOutcome.TrySetResult(false);
        _mediaService.Detach();
        try
        {
            CallDisconnected?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "CallDisconnected handler failed for {CallId}.", callId);
        }
    }

    private void RememberTerminateReason(ICall? call)
    {
        var info = call?.Resource?.ResultInfo;
        var reason = info is null
            ? null
            : $"Graph result {info.Code}/{info.Subcode}: {info.Message}";
        lock (_gate)
        {
            _lastCallState = call?.Resource?.State?.ToString() ?? _lastCallState;
            if (!string.IsNullOrWhiteSpace(call?.Id))
            {
                _lastCallId = call.Id;
            }

            if (!string.IsNullOrWhiteSpace(reason))
            {
                _lastTerminateReason = reason;
            }
        }

        if (reason is not null
            && reason.Contains("1203002", StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "Graph 500/1203002 means Teams aborted media negotiation for call {CallId}. From outside the VM run: openssl s_client -connect {Fqdn}:{Port} -servername {Fqdn}. NSG must allow inbound TCP {Port} plus UDP {UdpMin}-{UdpMax} from Teams (52.112.0.0/14, 52.122.0.0/15), egress TCP to those ranges (any dest port), cert SAN = {Fqdn}, public IP {PublicIp}, and Azure RSA TLS Issuing CA 03/04/07/08 in LocalMachine Intermediate CAs.",
                call?.Id,
                _media.ServiceFqdn,
                _media.MediaPublicPort,
                _media.ServiceFqdn,
                _media.MediaPublicPort,
                _media.MediaUdpMinPort,
                _media.MediaUdpMaxPort,
                _media.ServiceFqdn,
                _media.InstancePublicIpAddress);
        }
    }

    private void MarkJoinFinished()
    {
        lock (_gate)
        {
            _joinInProgress = false;
            _joinFinished = true;
            _lastCallState ??= _call?.Resource?.State?.ToString();
        }
    }

    private ILocalMediaSession CreateMediaSession(out bool receiveVideo, out bool sendVideo)
    {
        receiveVideo = false;
        sendVideo = false;
        var audio = new AudioSocketSettings
        {
            StreamDirections = StreamDirection.Sendrecv,
            SupportedAudioFormat = AudioFormat.Pcm16K,
            ReceiveUnmixedMeetingAudio = false
        };

        // Two sockets (Recvonly + Sendonly) are treated as multiview; the media stack then
        // requires every socket to have a receive direction and Join live fails with
        // "Multiview video sockets should have a receive direction". Voice coaching only
        // needs PCM audio, so join audio-only.
        _logger.LogInformation("Creating audio-only media session (PCM 16 kHz Sendrecv) so Join live can attach meeting audio.");
        return _client!.CreateMediaSession(audio, Array.Empty<VideoSocketSettings>());
    }

    private void LogCertificateDiagnostics()
    {
        if (string.IsNullOrWhiteSpace(_media.CertificateThumbprint))
        {
            return;
        }

        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            var thumb = _media.CertificateThumbprint.Replace(" ", string.Empty, StringComparison.Ordinal);
            var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumb, validOnly: false);
            if (found.Count == 0)
            {
                _logger.LogWarning(
                    "Teams media certificate was not found in LocalMachine\\My. The media platform will fail to start until the cert is installed with a private key.");
                return;
            }

            var cert = found[0];
            var names = CertificateDnsNames(cert);
            var fqdnMatch = HostNameMatches(_media.ServiceFqdn, names);
            var keyKind = DescribePrivateKey(cert);
            _logger.LogInformation(
                "Teams media certificate found. Subject={Subject} DnsNames={DnsNames} FqdnMatch={FqdnMatch} Key={Key} HasPrivateKey={HasPrivateKey} NotAfter={NotAfter:u}",
                cert.Subject,
                string.Join(", ", names),
                fqdnMatch,
                keyKind,
                cert.HasPrivateKey,
                cert.NotAfter);
            if (!fqdnMatch)
            {
                _logger.LogWarning(
                    "Certificate SAN/CN does not include ServiceFqdn {Fqdn}. Teams media TLS to {Fqdn}:8445 will fail with 500/1203002 until the cert matches.",
                    _media.ServiceFqdn,
                    _media.ServiceFqdn);
            }

            if (!string.IsNullOrWhiteSpace(_media.ServiceFqdn)
                && !string.IsNullOrWhiteSpace(_media.InstancePublicIpAddress)
                && IPAddress.TryParse(_media.InstancePublicIpAddress, out var expectedIp))
            {
                try
                {
                    var resolved = Dns.GetHostAddresses(_media.ServiceFqdn)
                        .Where(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        .ToArray();
                    var dnsMatch = resolved.Any(ip => ip.Equals(expectedIp));
                    _logger.LogInformation(
                        "ServiceFqdn {Fqdn} resolves to {Addresses}; configured public IP {PublicIp}; match={Match}.",
                        _media.ServiceFqdn,
                        resolved.Length == 0 ? "(none)" : string.Join(", ", resolved.Select(ip => ip.ToString())),
                        expectedIp,
                        dnsMatch);
                    if (!dnsMatch)
                    {
                        _logger.LogWarning(
                            "DNS for {Fqdn} does not point at {PublicIp}. Teams will connect to the DNS A record, not InstancePublicIpAddress.",
                            _media.ServiceFqdn,
                            expectedIp);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not resolve ServiceFqdn {Fqdn}.", _media.ServiceFqdn);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not inspect the Teams media certificate store.");
        }
    }

    private static string DescribePrivateKey(X509Certificate2 cert)
    {
        try
        {
            using var rsa = cert.GetRSAPrivateKey();
            return rsa switch
            {
                RSACng cng => $"CNG/{cng.Key.Provider}",
                RSACryptoServiceProvider csp => $"CSP/{csp.CspKeyContainerInfo.ProviderName}",
                null => cert.HasPrivateKey ? "private-key-present" : "no-private-key",
                _ => rsa.GetType().Name
            };
        }
        catch (Exception)
        {
            return cert.HasPrivateKey ? "unreadable-private-key" : "no-private-key";
        }
    }

    internal static IReadOnlyList<string> CertificateDnsNames(X509Certificate2 cert)
    {
        var names = new List<string>();
        var cn = cert.GetNameInfo(X509NameType.DnsName, false);
        if (!string.IsNullOrWhiteSpace(cn))
        {
            names.Add(cn);
        }

        foreach (var extension in cert.Extensions)
        {
            if (extension is not X509SubjectAlternativeNameExtension san)
            {
                continue;
            }

            foreach (var dns in san.EnumerateDnsNames())
            {
                if (!string.IsNullOrWhiteSpace(dns) && !names.Contains(dns, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(dns);
                }
            }
        }

        return names;
    }

    internal static bool HostNameMatches(string? fqdn, IEnumerable<string> names)
    {
        if (string.IsNullOrWhiteSpace(fqdn))
        {
            return false;
        }

        foreach (var name in names)
        {
            if (name.Equals(fqdn, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (name.StartsWith("*.", StringComparison.Ordinal) && fqdn.EndsWith(name[1..], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static OrganizerMeetingInfo CreateOrganizerMeetingInfo(string organizerId, string tenantId)
    {
        var user = new Identity
        {
            Id = organizerId,
            AdditionalData = new Dictionary<string, object>
            {
                ["tenantId"] = tenantId
            }
        };
        return new OrganizerMeetingInfo
        {
            Organizer = new IdentitySet { User = user },
            AdditionalData = new Dictionary<string, object>
            {
                ["allowConversationWithoutHost"] = true
            }
        };
    }

    private void ResetJoinOutcome()
        => _joinOutcome = NewJoinOutcomeSource();

    private static TaskCompletionSource<bool> NewJoinOutcomeSource()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task<bool> WaitUntilEstablishedAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (_call?.Resource?.State == CallState.Established)
        {
            _joinOutcome.TrySetResult(true);
            return true;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            return await _joinOutcome.Task.WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "Teams call {CallId} did not reach Established within {TimeoutSeconds}s. Last state={State}. {Reason}",
                _call?.Id,
                (int)timeout.TotalSeconds,
                _call?.Resource?.State,
                _lastTerminateReason ?? $"Graph may not be completing the call at {_media.NotificationUrl}.");
            return false;
        }
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    /// <summary>
    /// Forwards native media-platform traces to the worker logger.
    /// Verbose is written at Information so it is visible with the default log level.
    /// </summary>
    private sealed class MediaPlatformTraceLogger : IMediaPlatformLogger
    {
        private readonly ILogger _logger;

        public MediaPlatformTraceLogger(ILogger logger) => _logger = logger;

        public void WriteLog(Microsoft.Skype.Bots.Media.LogLevel level, string logStatement)
        {
            var mapped = level switch
            {
                Microsoft.Skype.Bots.Media.LogLevel.Error => Microsoft.Extensions.Logging.LogLevel.Error,
                Microsoft.Skype.Bots.Media.LogLevel.Warning => Microsoft.Extensions.Logging.LogLevel.Warning,
                _ => Microsoft.Extensions.Logging.LogLevel.Information
            };
            _logger.Log(mapped, "[SkypeBotsMediaPlatform] {Message}", logStatement);
        }
    }
}
