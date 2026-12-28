using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AchPay.Abstractions.Transmissions;
using AchPay.Logic.Transmissions;
using AchPay.Logic.Transmissions.Transports;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Renci.SshNet.Common;

namespace AchPay.Logic.Tests;

public sealed class OdfiTransportsTests
{
    private static OdfiTransmissionRequest SampleRequest(string fileName = "ACH-20261228-A.ach")
    {
        byte[] bytes = Encoding.ASCII.GetBytes(new string('1', 94));
        return new OdfiTransmissionRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            fileName,
            Convert.ToHexStringLower(SHA256.HashData(bytes)),
            " 021000021",
            "0123456789",
            new DateOnly(2026, 12, 28),
            "A",
            1,
            1,
            1000L,
            0L,
            bytes,
            "ach-tx:test-1");
    }

    [Theory]
    [InlineData("Accept", OdfiTransmissionOutcome.Accepted)]
    [InlineData("PendingAck", OdfiTransmissionOutcome.PendingAcknowledgment)]
    [InlineData("Reject", OdfiTransmissionOutcome.Rejected)]
    [InlineData("TransientFailure", OdfiTransmissionOutcome.TransientFailure)]
    [InlineData("PermanentFailure", OdfiTransmissionOutcome.PermanentFailure)]
    public async Task LocalMockOdfiTransport_ReturnsConfiguredModeOutcome(string mode, OdfiTransmissionOutcome expected)
    {
        LocalMockOdfiTransport transport = new(
            Options.Create(new AchTransmissionOptions { LocalMock = new LocalMockOdfiOptions { Mode = mode } }),
            TimeProvider.System);

        OdfiTransmissionResponse response = await transport.TransmitAsync(SampleRequest());
        Assert.Equal(expected, response.Outcome);
    }

    [Theory]
    [InlineData("Acknowledged", OdfiAcknowledgmentStatus.Acknowledged)]
    [InlineData("Rejected", OdfiAcknowledgmentStatus.Rejected)]
    [InlineData("Pending", OdfiAcknowledgmentStatus.Pending)]
    public async Task LocalMockOdfiTransport_PollsPendingAckToConfiguredResolution(string resolution, OdfiAcknowledgmentStatus expected)
    {
        LocalMockOdfiTransport transport = new(
            Options.Create(new AchTransmissionOptions
            {
                LocalMock = new LocalMockOdfiOptions { Mode = "PendingAck", AckPollResolution = resolution }
            }),
            TimeProvider.System);

        OdfiTransmissionRequest req = SampleRequest();
        OdfiTransmissionResponse txResp = await transport.TransmitAsync(req);
        Assert.Equal(OdfiTransmissionOutcome.PendingAcknowledgment, txResp.Outcome);

        OdfiAcknowledgmentResponse ackResp = await transport.PollAcknowledgmentAsync(
            new OdfiAcknowledgmentPollRequest(req.FileId, req.TransmissionId, req.FileName, txResp.OdfiReferenceId));
        Assert.Equal(expected, ackResp.Status);
    }

    [Fact]
    public async Task BankApiOdfiTransport_SendsExpectedHeadersAndMapsStatusesAndAckPolling()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedIdempotency = null;
        string? capturedFileId = null;
        string? capturedSha = null;
        string? capturedAuth = null;
        HttpStatusCode statusToReturn = HttpStatusCode.Accepted;
        object? bodyToReturn = new { referenceId = "BANK-REF-1", status = "PENDING_ACK", acknowledgmentCode = "P01" };

        using StubHttpMessageHandler handler = new(request =>
        {
            capturedRequest = request;
            capturedIdempotency = request.Headers.TryGetValues("Idempotency-Key", out var idem) ? idem.Single() : null;
            capturedFileId = request.Headers.TryGetValues("X-Ach-File-Id", out var fid) ? fid.Single() : null;
            capturedSha = request.Headers.TryGetValues("X-Ach-Content-Sha256", out var sha) ? sha.Single() : null;
            capturedAuth = request.Headers.Authorization?.ToString();

            HttpResponseMessage resp = new(statusToReturn);
            if (bodyToReturn is not null)
            {
                resp.Content = new StringContent(JsonSerializer.Serialize(bodyToReturn), Encoding.UTF8, "application/json");
            }

            return Task.FromResult(resp);
        });

        using HttpClient httpClient = new(handler);
        BankApiOdfiTransport transport = new(
            httpClient,
            Options.Create(new AchTransmissionOptions
            {
                Transport = "BankApi",
                BankApi = new BankApiOdfiOptions
                {
                    BaseUri = "https://odfi.example.com",
                    BearerToken = "secret-token-value"
                }
            }),
            TimeProvider.System,
            NullLogger<BankApiOdfiTransport>.Instance);

        OdfiTransmissionRequest req = SampleRequest();

        // 202 PendingAck
        OdfiTransmissionResponse pendingResp = await transport.TransmitAsync(req);
        Assert.Equal(OdfiTransmissionOutcome.PendingAcknowledgment, pendingResp.Outcome);
        Assert.Equal("BANK-REF-1", pendingResp.OdfiReferenceId);
        Assert.Equal(req.IdempotencyKey, capturedIdempotency);
        Assert.Equal(req.FileId.ToString("D"), capturedFileId);
        Assert.Equal(req.ContentSha256, capturedSha);
        Assert.Equal("Bearer secret-token-value", capturedAuth);
        Assert.Equal(HttpMethod.Post, capturedRequest?.Method);

        // 200 Accepted
        statusToReturn = HttpStatusCode.OK;
        bodyToReturn = new { referenceId = "BANK-REF-2", status = "ACCEPTED", acknowledgmentCode = "ACK" };
        Assert.Equal(OdfiTransmissionOutcome.Accepted, (await transport.TransmitAsync(req)).Outcome);

        // 422 Rejected
        statusToReturn = HttpStatusCode.UnprocessableEntity;
        bodyToReturn = null;
        Assert.Equal(OdfiTransmissionOutcome.Rejected, (await transport.TransmitAsync(req)).Outcome);

        // 429 & 500 TransientFailure
        statusToReturn = HttpStatusCode.TooManyRequests;
        Assert.Equal(OdfiTransmissionOutcome.TransientFailure, (await transport.TransmitAsync(req)).Outcome);
        statusToReturn = HttpStatusCode.InternalServerError;
        Assert.Equal(OdfiTransmissionOutcome.TransientFailure, (await transport.TransmitAsync(req)).Outcome);

        // 403 PermanentFailure
        statusToReturn = HttpStatusCode.Forbidden;
        Assert.Equal(OdfiTransmissionOutcome.PermanentFailure, (await transport.TransmitAsync(req)).Outcome);

        // Ack poll GET
        statusToReturn = HttpStatusCode.OK;
        bodyToReturn = new { referenceId = "BANK-REF-1", status = "ACKNOWLEDGED", acknowledgmentCode = "OK" };
        OdfiAcknowledgmentResponse ack = await transport.PollAcknowledgmentAsync(
            new OdfiAcknowledgmentPollRequest(req.FileId, req.TransmissionId, req.FileName, "BANK-REF-1"));
        Assert.Equal(OdfiAcknowledgmentStatus.Acknowledged, ack.Status);
        Assert.Equal(HttpMethod.Get, capturedRequest?.Method);
        Assert.Contains("/BANK-REF-1/acknowledgment", capturedRequest?.RequestUri?.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BankApiOdfiTransport_RejectsNonLoopbackHttpUri()
    {
        using HttpClient httpClient = new(new StubHttpMessageHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        BankApiOdfiTransport transport = new(
            httpClient,
            Options.Create(new AchTransmissionOptions
            {
                Transport = "BankApi",
                BankApi = new BankApiOdfiOptions { BaseUri = "http://remote-bank.example.com" }
            }),
            TimeProvider.System,
            NullLogger<BankApiOdfiTransport>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => transport.TransmitAsync(SampleRequest()));
    }

    [Fact]
    public void SftpHostKeyVerifier_ValidatesPinnedSha256FormatsAndRejectsMismatch()
    {
        byte[] hostKey = Encoding.ASCII.GetBytes("ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAITestKey");
        byte[] hash = SHA256.HashData(hostKey);
        string base64Unpadded = $"SHA256:{Convert.ToBase64String(hash).TrimEnd('=')}";
        string hex = Convert.ToHexString(hash);

        Assert.True(SftpHostKeyVerifier.TryParseExpectedSha256(base64Unpadded, out byte[] parsedBase64));
        Assert.True(SftpHostKeyVerifier.Verify(hostKey, parsedBase64));

        Assert.True(SftpHostKeyVerifier.TryParseExpectedSha256(hex, out byte[] parsedHex));
        Assert.True(SftpHostKeyVerifier.Verify(hostKey, parsedHex));

        byte[] wrongHostKey = Encoding.ASCII.GetBytes("ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIWrongKey");
        Assert.False(SftpHostKeyVerifier.Verify(wrongHostKey, parsedBase64));

        Assert.False(SftpHostKeyVerifier.TryParseExpectedSha256("SHA256:not-valid-base64!!!", out _));
        Assert.False(SftpHostKeyVerifier.TryParseExpectedSha256("1234", out _));
    }

    [Fact]
    public async Task SftpOdfiTransport_UploadsToTempThenRenamesAtomicallyAndCleansTempOnRenameFailure()
    {
        FakeSftpSession session = new();
        SftpOdfiTransport transport = new(
            new FakeSftpSessionFactory(session),
            Options.Create(new AchTransmissionOptions
            {
                Transport = "Sftp",
                Sftp = new SftpOdfiOptions
                {
                    RemoteUploadDirectory = "/inbound",
                    RemoteAckDirectory = "/acks"
                }
            }),
            TimeProvider.System,
            NullLogger<SftpOdfiTransport>.Instance);

        OdfiTransmissionRequest req = SampleRequest("batch-a.ach");
        OdfiTransmissionResponse ok = await transport.TransmitAsync(req);

        Assert.Equal(OdfiTransmissionOutcome.PendingAcknowledgment, ok.Outcome);
        Assert.Equal("/inbound/batch-a.ach", ok.OdfiReferenceId);
        Assert.Equal(2, session.Operations.Count);
        Assert.StartsWith("UPLOAD:/inbound/.batch-a.ach.", session.Operations[0], StringComparison.Ordinal);
        Assert.EndsWith(".tmp", session.Operations[0], StringComparison.Ordinal);
        Assert.StartsWith("RENAME:/inbound/.batch-a.ach.", session.Operations[1], StringComparison.Ordinal);
        Assert.EndsWith("->/inbound/batch-a.ach", session.Operations[1], StringComparison.Ordinal);

        // Path traversal rejected
        OdfiTransmissionResponse traversal = await transport.TransmitAsync(SampleRequest("../escape.ach"));
        Assert.Equal(OdfiTransmissionOutcome.PermanentFailure, traversal.Outcome);

        // Rename failure triggers .tmp cleanup
        FakeSftpSession failingSession = new() { ThrowOnRename = true };
        SftpOdfiTransport failingTransport = new(
            new FakeSftpSessionFactory(failingSession),
            Options.Create(new AchTransmissionOptions
            {
                Transport = "Sftp",
                Sftp = new SftpOdfiOptions { RemoteUploadDirectory = "/inbound" }
            }),
            TimeProvider.System,
            NullLogger<SftpOdfiTransport>.Instance);

        OdfiTransmissionResponse failed = await failingTransport.TransmitAsync(req);
        Assert.Equal(OdfiTransmissionOutcome.TransientFailure, failed.Outcome);
        Assert.Contains(failingSession.Operations, op => op.StartsWith("DELETE:/inbound/.batch-a.ach.", StringComparison.Ordinal));

        // Poll .ack and .rej markers
        session.ExistingPaths.Add("/acks/batch-a.ach.ack");
        OdfiAcknowledgmentResponse acked = await transport.PollAcknowledgmentAsync(
            new OdfiAcknowledgmentPollRequest(req.FileId, req.TransmissionId, "batch-a.ach", ok.OdfiReferenceId));
        Assert.Equal(OdfiAcknowledgmentStatus.Acknowledged, acked.Status);

        session.ExistingPaths.Add("/acks/batch-a.ach.rej");
        OdfiAcknowledgmentResponse rejected = await transport.PollAcknowledgmentAsync(
            new OdfiAcknowledgmentPollRequest(req.FileId, req.TransmissionId, "batch-a.ach", ok.OdfiReferenceId));
        Assert.Equal(OdfiAcknowledgmentStatus.Rejected, rejected.Status);
    }

    [Fact]
    public void AchTransmissionStartupValidator_EnforcesProductionAndTransportSecurityRules()
    {
        // Production rejects blank and LocalMock.
        Assert.Throws<InvalidOperationException>(() =>
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions { Transport = "" }, isProduction: true));
        Assert.Throws<InvalidOperationException>(() =>
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions { Transport = "LocalMock" }, isProduction: true));

        // Non-production blank defaults to LocalMock.
        Assert.Equal(
            AchTransmissionConstants.TransportLocalMock,
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions { Transport = "" }, isProduction: false));

        // BankApi requires HTTPS except loopback.
        Assert.Throws<InvalidOperationException>(() =>
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions
            {
                Transport = "BankApi",
                BankApi = new BankApiOdfiOptions { BaseUri = "http://bank.example.com" }
            }, isProduction: true));
        Assert.Equal(
            AchTransmissionConstants.TransportBankApi,
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions
            {
                Transport = "BankApi",
                BankApi = new BankApiOdfiOptions { BaseUri = "https://bank.example.com" }
            }, isProduction: true));
        Assert.Equal(
            AchTransmissionConstants.TransportBankApi,
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions
            {
                Transport = "BankApi",
                BankApi = new BankApiOdfiOptions { BaseUri = "http://localhost:8080" }
            }, isProduction: false));

        // Sftp requires pinned SHA-256 host key fingerprint and auth material.
        string validFingerprint = $"SHA256:{Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes("test-key")))}";
        Assert.Throws<InvalidOperationException>(() =>
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions
            {
                Transport = "Sftp",
                Sftp = new SftpOdfiOptions { Host = "sftp.bank.example", Username = "ach", Password = "pw", ExpectedHostKeySha256 = "" }
            }, isProduction: true));
        Assert.Equal(
            AchTransmissionConstants.TransportSftp,
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions
            {
                Transport = "Sftp",
                Sftp = new SftpOdfiOptions { Host = "sftp.bank.example", Username = "ach", Password = "pw", ExpectedHostKeySha256 = validFingerprint }
            }, isProduction: true));

        // Invalid lock/retry bounds rejected.
        Assert.Throws<InvalidOperationException>(() =>
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions { LockLeaseSeconds = 20, LockRenewIntervalSeconds = 20 }, isProduction: false));
        Assert.Throws<InvalidOperationException>(() =>
            AchTransmissionStartupValidator.Validate(new AchTransmissionOptions { MaxAttempts = 0 }, isProduction: false));
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return _handler(request);
        }
    }

    private sealed class FakeSftpSessionFactory : ISftpSessionFactory
    {
        private readonly ISftpSession _session;

        public FakeSftpSessionFactory(ISftpSession session)
        {
            _session = session;
        }

        public Task<ISftpSession> ConnectAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_session);
        }
    }

    private sealed class FakeSftpSession : ISftpSession
    {
        public List<string> Operations { get; } = [];
        public HashSet<string> ExistingPaths { get; } = new(StringComparer.Ordinal);
        public bool ThrowOnRename { get; set; }

        public Task UploadFileAsync(Stream content, string remotePath, CancellationToken cancellationToken)
        {
            Operations.Add($"UPLOAD:{remotePath}");
            ExistingPaths.Add(remotePath);
            return Task.CompletedTask;
        }

        public Task RenameFileAsync(string oldPath, string newPath, CancellationToken cancellationToken)
        {
            Operations.Add($"RENAME:{oldPath}->{newPath}");
            if (ThrowOnRename)
            {
                throw new SshException("Simulated rename failure.");
            }

            ExistingPaths.Remove(oldPath);
            ExistingPaths.Add(newPath);
            return Task.CompletedTask;
        }

        public Task DeleteFileIfExistsAsync(string remotePath, CancellationToken cancellationToken)
        {
            Operations.Add($"DELETE:{remotePath}");
            ExistingPaths.Remove(remotePath);
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string remotePath, CancellationToken cancellationToken)
        {
            return Task.FromResult(ExistingPaths.Contains(remotePath));
        }

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
