using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public sealed class GraphCallEndedParserTests
{
    [Fact]
    public void TerminatedCallState_IsEnded()
    {
        var json = """
            {
              "value": [
                {
                  "changeType": "updated",
                  "resourceUrl": "/app/calls/4d1f8b69-2832-45ef-812a-1b6c3f8e9a01",
                  "resourceData": {
                    "@odata.type": "#microsoft.graph.call",
                    "state": "terminated"
                  }
                }
              ]
            }
            """;

        Assert.True(GraphCallEndedParser.IsCallEnded(json));
    }

    [Fact]
    public void DeletedCallResource_IsEnded()
    {
        var json = """
            {
              "value": [
                {
                  "changeType": "deleted",
                  "resource": "communications/calls/0d004b80-3014-46a5-94fd-88846706882f"
                }
              ]
            }
            """;

        Assert.True(GraphCallEndedParser.IsCallEnded(json));
    }

    [Fact]
    public void ParticipantDeleted_IsNotCallEnded()
    {
        var json = """
            {
              "value": [
                {
                  "changeType": "deleted",
                  "resourceUrl": "/app/calls/4d1f8b69-2832-45ef-812a-1b6c3f8e9a01/participants/user-1"
                }
              ]
            }
            """;

        Assert.False(GraphCallEndedParser.IsCallEnded(json));
    }

    [Fact]
    public void EstablishedCall_IsNotEnded()
    {
        var json = """
            {
              "value": [
                {
                  "changeType": "updated",
                  "resourceUrl": "/app/calls/4d1f8b69-2832-45ef-812a-1b6c3f8e9a01",
                  "resourceData": {
                    "@odata.type": "#microsoft.graph.call",
                    "state": "established"
                  }
                }
              ]
            }
            """;

        Assert.False(GraphCallEndedParser.IsCallEnded(json));
    }

    [Theory]
    [InlineData("terminated", true)]
    [InlineData("Terminating", true)]
    [InlineData("established", false)]
    [InlineData(null, false)]
    public void TerminatedState_MatchesCallLearnerHangUp(string? state, bool expected)
    {
        Assert.Equal(expected, GraphCallEndedParser.IsTerminatedState(state));
    }

    [Fact]
    public void StringResourceData_IsEnded()
    {
        var json = """
            {
              "value": [
                {
                  "changeType": "updated",
                  "resourceUrl": "/app/calls/4d1f8b69-2832-45ef-812a-1b6c3f8e9a01",
                  "resourceData": "{\"@odata.type\":\"#microsoft.graph.call\",\"state\":\"terminated\"}"
                }
              ]
            }
            """;

        Assert.True(GraphCallEndedParser.IsCallEnded(json));
    }

    [Fact]
    public void EncryptedPayload_IsNotEndedWithoutWorkerState()
    {
        var json = """
            {
              "value": [
                {
                  "encryptedContent": {
                    "data": "abc",
                    "dataKey": "def"
                  }
                }
              ]
            }
            """;

        Assert.False(GraphCallEndedParser.IsCallEnded(json));
        Assert.False(GraphCallEndedParser.ShouldCompleteLiveJoin(json, attached: true, joining: false, lastCallState: "Established"));
        Assert.True(GraphCallEndedParser.ShouldCompleteLiveJoin(json, attached: false, joining: false, lastCallState: "Terminated"));
    }

    [Fact]
    public void StaleEstablishedFlag_DoesNotBlockCompleteAfterHangUp()
    {
        Assert.True(GraphCallEndedParser.ShouldCompleteLiveJoin(
            json: null,
            attached: false,
            joining: false,
            lastCallState: "Terminated"));
        Assert.False(GraphCallEndedParser.ShouldCompleteLiveJoin(
            json: null,
            attached: true,
            joining: false,
            lastCallState: "Terminated"));
    }
}
