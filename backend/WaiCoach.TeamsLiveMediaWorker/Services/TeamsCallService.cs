using System.Net;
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
    private readonly ILogger<TeamsCallService> _logger;
    private ICommunicationsClient? _client;
    private ICall? _call;

    public TeamsCallService(
        IOptions<TeamsMediaOptions> media,
        IOptions<MicrosoftGraphOptions> graph,
        WaiCoachApiClient api,
        TeamsMediaService mediaService,
        ILogger<TeamsCallService> logger)
    {
        _media = media.Value;
        _graph = graph.Value;
        _api = api;
        _mediaService = mediaService;
        _logger = logger;
    }

    public bool IsLiveMediaConfigured =>
        _media.EnableLiveTeamsMedia
        && !string.IsNullOrWhiteSpace(_media.CertificateThumbprint)
        && !string.IsNullOrWhiteSpace(_media.ServiceFqdn)
        && !string.IsNullOrWhiteSpace(_media.NotificationUrl)
        && !string.IsNullOrWhiteSpace(_graph.ClientId)
        && !string.IsNullOrWhiteSpace(_graph.ClientSecret)
        && !string.IsNullOrWhiteSpace(_graph.TenantId);

    public async Task TryJoinAndAttachAsync(
        Guid? meetingId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_media.EnableLiveTeamsMedia)
        {
            _logger.LogInformation(
                "Phase 7 live Teams media is off. TTS stays local (phase6.wav). To send audio into a meeting, set TeamsMedia:EnableLiveTeamsMedia and cert/FQDN/ports on a Windows x64 VM. Do not use the existing service-hosted Add AI / Call learner paths for this.");
            return;
        }

        if (!IsLiveMediaConfigured)
        {
            _logger.LogWarning(
                "Phase 7 EnableLiveTeamsMedia is true but CertificateThumbprint, ServiceFqdn, NotificationUrl, or MicrosoftGraph ClientId/Secret/TenantId is missing.");
            return;
        }

        var id = meetingId is Guid value && value != Guid.Empty ? value : _media.TestMeetingId;
        if (id == Guid.Empty)
        {
            _logger.LogWarning("Phase 7: no meeting id. Click Join live or set TeamsMedia:TestMeetingId.");
            return;
        }

        try
        {
            InitializeClient();
            var meeting = await _api.GetMeetingAsync(id, cancellationToken);
            if (meeting is null || !TeamsJoinUrlParser.TryParse(meeting.JoinUrl, out var join))
            {
                _logger.LogWarning("Phase 7: meeting {MeetingId} has no parseable Teams join URL.", id);
                return;
            }

            var tenantId = join.TenantId ?? _graph.TenantId;
            var chatInfo = new ChatInfo
            {
                ThreadId = join.ThreadId,
                MessageId = join.MessageId
            };
            var meetingInfo = new OrganizerMeetingInfo
            {
                Organizer = new IdentitySet
                {
                    User = new Identity
                    {
                        Id = join.OrganizerId
                    }
                }
            };

            var mediaSession = CreateMediaSession();
            var joinParams = new JoinMeetingParameters(chatInfo, meetingInfo, mediaSession)
            {
                TenantId = tenantId
            };

            _call = await _client!.Calls().AddAsync(joinParams, Guid.NewGuid()).ConfigureAwait(false);
            _mediaService.Attach(_call.GetLocalMediaSession().AudioSocket);
            _logger.LogInformation("Phase 7 joined Teams meeting as Graph call {CallId}.", _call.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Phase 7 could not join live Teams media. Typical causes: not Windows Server x64, missing cert, media ports blocked, or NotificationUrl unreachable. Existing Call learner still uses service-hosted media.");
            _mediaService.Attach(null);
        }
    }

    private void InitializeClient()
    {
        if (_client is not null)
        {
            return;
        }

        var graphLogger = new GraphLogger("WaiCoach.TeamsLiveMediaWorker");
        var builder = new CommunicationsClientBuilder("WaiCoach.TeamsLiveMediaWorker", _graph.ClientId, graphLogger);
        var auth = new GraphRequestAuthProvider(_graph.ClientId, _graph.ClientSecret, _graph.TenantId, graphLogger);
        var mediaPlatform = new MediaPlatformSettings
        {
            ApplicationId = _graph.ClientId,
            MediaPlatformInstanceSettings = new MediaPlatformInstanceSettings
            {
                CertificateThumbprint = _media.CertificateThumbprint,
                InstanceInternalPort = _media.MediaInternalPort,
                InstancePublicPort = _media.MediaPublicPort,
                InstancePublicIPAddress = IPAddress.Any,
                ServiceFqdn = _media.ServiceFqdn
            }
        };

        builder.SetAuthenticationProvider(auth);
        builder.SetNotificationUrl(new Uri(_media.NotificationUrl));
        builder.SetMediaPlatformSettings(mediaPlatform);
        builder.SetServiceBaseUrl(new Uri("https://graph.microsoft.com/v1.0"));
        _client = builder.Build();
    }

    private ILocalMediaSession CreateMediaSession()
    {
        return _client!.CreateMediaSession(
            new AudioSocketSettings
            {
                StreamDirections = StreamDirection.Sendrecv,
                SupportedAudioFormat = AudioFormat.Pcm16K,
                ReceiveUnmixedMeetingAudio = false
            },
            videoSocketSettings: Array.Empty<VideoSocketSettings>());
    }
}
