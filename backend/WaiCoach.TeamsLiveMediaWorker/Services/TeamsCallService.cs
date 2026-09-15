using System.Net;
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
    private TaskCompletionSource _established = NewEstablishedSource();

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
                return _call?.Resource?.State == CallState.Established
                    || _established.Task.IsCompletedSuccessfully;
            }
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

            ResetEstablished();
            lock (_gate)
            {
                _activeMeetingId = id;
                _lastJoinMeetingId = id;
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
            await WaitUntilEstablishedAsync(TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
            if (_call?.Resource?.State != CallState.Established
                && !_established.Task.IsCompletedSuccessfully)
            {
                _logger.LogWarning(
                    "Teams call {CallId} for meeting {MeetingId} did not establish. Graph calling notifications may not be reaching {NotifyUrl}.",
                    _call?.Id,
                    id,
                    _media.NotificationUrl);
                _mediaService.Attach(null);
                return;
            }

            _logger.LogInformation(
                "Teams call connected as Graph call {CallId} for meeting {MeetingId}. state={State}",
                _call.Id,
                id,
                _call.Resource?.State);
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
            _logger.LogWarning(ex, "Hang-up failed for call {CallId}.", call.Id);
        }
        finally
        {
            _mediaService.Detach();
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
            var publicIp = IPAddress.Any;
            if (!string.IsNullOrWhiteSpace(_media.InstancePublicIpAddress)
                && IPAddress.TryParse(_media.InstancePublicIpAddress, out var parsed))
            {
                publicIp = parsed;
            }

            var mediaPlatform = new MediaPlatformSettings
            {
                ApplicationId = _graph.ClientId,
                MediaPlatformInstanceSettings = new MediaPlatformInstanceSettings
                {
                    CertificateThumbprint = _media.CertificateThumbprint,
                    InstanceInternalPort = _media.MediaInternalPort,
                    InstancePublicPort = _media.MediaPublicPort,
                    InstancePublicIPAddress = publicIp,
                    ServiceFqdn = _media.ServiceFqdn
                }
            };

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
            if (state == CallState.Established)
            {
                _logger.LogInformation("Teams call connected (established) {CallId}.", call.Id);
                _established.TrySetResult();
                SyncIncomingVideoSubscriptions(call);
            }
            else if (state is CallState.Terminated or CallState.Terminating)
            {
                _logger.LogInformation("Call disconnected: state {State} for {CallId}.", state, call.Id);
                HandleCallTerminated(call.Id);
            }
        };

        if (call.Resource?.State == CallState.Established)
        {
            _established.TrySetResult();
        }

        try
        {
            call.Participants.OnUpdated += (_, args) =>
            {
                foreach (var participant in args.AddedResources)
                {
                    participant.OnUpdated += (_, _) => SyncIncomingVideoSubscriptions(call);
                }

                SyncIncomingVideoSubscriptions(call);
            };

            foreach (var participant in call.Participants)
            {
                participant.OnUpdated += (_, _) => SyncIncomingVideoSubscriptions(call);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not observe Teams participants for incoming video; audio continues.");
        }
    }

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
            resource?.IsInLobby == true);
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

    private ILocalMediaSession CreateMediaSession(out bool receiveVideo, out bool sendVideo)
    {
        var audio = new AudioSocketSettings
        {
            StreamDirections = StreamDirection.Sendrecv,
            SupportedAudioFormat = AudioFormat.Pcm16K,
            ReceiveUnmixedMeetingAudio = false
        };

        receiveVideo = false;
        sendVideo = false;
        try
        {
            var receive = IncomingVideoSocketSettings.CreateReceiveOnly();
            var send = OutgoingVideoSocketSettings.CreateH264Send();
            var session = _client!.CreateMediaSession(audio, new[] { receive, send });
            receiveVideo = true;
            sendVideo = true;
            _logger.LogInformation(
                "Video sockets created. receive=Recvonly/NV12 send=Sendonly/{Format} mediaType=Video",
                OutgoingVideoSocketSettings.PrimarySendFormat);
            return session;
        }
        catch (Exception bothEx)
        {
            _logger.LogWarning(bothEx, "Could not create receive+send video sockets; trying receive-only.");
            try
            {
                var receive = IncomingVideoSocketSettings.CreateReceiveOnly();
                var session = _client!.CreateMediaSession(audio, new[] { receive });
                receiveVideo = true;
                _logger.LogInformation(
                    "Video socket created. direction={Direction} color={Color} mediaType={MediaType}",
                    receive.StreamDirections,
                    receive.ReceiveColorFormat,
                    receive.MediaType);
                return session;
            }
            catch (Exception receiveEx)
            {
                _logger.LogWarning(receiveEx, "Incoming video socket could not be created; trying send-only.");
                try
                {
                    var send = OutgoingVideoSocketSettings.CreateH264Send();
                    var session = _client!.CreateMediaSession(audio, new[] { send });
                    sendVideo = true;
                    _logger.LogInformation(
                        "Outgoing video socket created without incoming video. format={Format}",
                        OutgoingVideoSocketSettings.PrimarySendFormat);
                    return session;
                }
                catch (Exception sendEx)
                {
                    _logger.LogWarning(sendEx, "Video sockets could not be created; continuing with audio only.");
                    return _client!.CreateMediaSession(audio, Array.Empty<VideoSocketSettings>());
                }
            }
        }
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
            _logger.LogInformation(
                "Teams media certificate found. Subject={Subject} HasPrivateKey={HasPrivateKey} NotAfter={NotAfter:u}",
                cert.Subject,
                cert.HasPrivateKey,
                cert.NotAfter);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not inspect the Teams media certificate store.");
        }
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

    private void ResetEstablished()
        => _established = NewEstablishedSource();

    private static TaskCompletionSource NewEstablishedSource()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task WaitUntilEstablishedAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (_call?.Resource?.State == CallState.Established)
        {
            _established.TrySetResult();
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await _established.Task.WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "Teams call {CallId} did not reach Established within {TimeoutSeconds}s. Graph may not be reaching {NotifyUrl}.",
                _call?.Id,
                (int)timeout.TotalSeconds,
                _media.NotificationUrl);
        }
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
