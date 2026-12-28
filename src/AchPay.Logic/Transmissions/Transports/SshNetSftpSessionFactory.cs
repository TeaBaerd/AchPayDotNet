using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace AchPay.Logic.Transmissions.Transports;

internal sealed class SshNetSftpSessionFactory : ISftpSessionFactory
{
    private readonly SftpOdfiOptions _options;

    public SshNetSftpSessionFactory(IOptions<AchTransmissionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Sftp ?? new SftpOdfiOptions();
    }

    public async Task<ISftpSession> ConnectAsync(CancellationToken cancellationToken)
    {
        byte[] expectedFingerprint = SftpHostKeyVerifier.ParseExpectedSha256(_options.ExpectedHostKeySha256);
        List<AuthenticationMethod> authMethods = [];
        List<IDisposable> disposables = [];

        try
        {
            if (!string.IsNullOrWhiteSpace(_options.PrivateKeyPem))
            {
                byte[] pemBytes = Encoding.UTF8.GetBytes(_options.PrivateKeyPem);
                try
                {
                    using MemoryStream keyStream = new(pemBytes, writable: false);
                    PrivateKeyFile keyFile = string.IsNullOrEmpty(_options.PrivateKeyPassphrase)
                        ? new PrivateKeyFile(keyStream)
                        : new PrivateKeyFile(keyStream, _options.PrivateKeyPassphrase);
                    disposables.Add(keyFile);
                    authMethods.Add(new PrivateKeyAuthenticationMethod(_options.Username.Trim(), keyFile));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(pemBytes);
                }
            }
            else if (!string.IsNullOrWhiteSpace(_options.PrivateKeyPath))
            {
                PrivateKeyFile keyFile = string.IsNullOrEmpty(_options.PrivateKeyPassphrase)
                    ? new PrivateKeyFile(_options.PrivateKeyPath.Trim())
                    : new PrivateKeyFile(_options.PrivateKeyPath.Trim(), _options.PrivateKeyPassphrase);
                disposables.Add(keyFile);
                authMethods.Add(new PrivateKeyAuthenticationMethod(_options.Username.Trim(), keyFile));
            }

            if (!string.IsNullOrWhiteSpace(_options.Password))
            {
                authMethods.Add(new PasswordAuthenticationMethod(_options.Username.Trim(), _options.Password));
            }

            TimeSpan timeout = TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds));
            ConnectionInfo connectionInfo = new(_options.Host.Trim(), _options.Port, _options.Username.Trim(), [.. authMethods])
            {
                Timeout = timeout
            };

            SftpClient client = new(connectionInfo)
            {
                OperationTimeout = timeout
            };

            bool hostKeyChecked = false;
            client.HostKeyReceived += (_, e) =>
            {
                hostKeyChecked = true;
                e.CanTrust = SftpHostKeyVerifier.Verify(e.HostKey, expectedFingerprint);
            };

            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!hostKeyChecked)
            {
                client.Dispose();
                throw new SshConnectionException("SFTP server did not present a verifiable host key.");
            }

            return new SshNetSftpSession(client, disposables);
        }
        catch
        {
            foreach (IDisposable disposable in disposables)
            {
                disposable.Dispose();
            }

            throw;
        }
    }

    private sealed class SshNetSftpSession : ISftpSession
    {
        private readonly SftpClient _client;
        private readonly List<IDisposable> _disposables;

        public SshNetSftpSession(SftpClient client, List<IDisposable> disposables)
        {
            _client = client;
            _disposables = disposables;
        }

        public Task UploadFileAsync(Stream content, string remotePath, CancellationToken cancellationToken)
        {
            return _client.UploadFileAsync(content, remotePath, cancellationToken);
        }

        public Task RenameFileAsync(string oldPath, string newPath, CancellationToken cancellationToken)
        {
            return _client.RenameFileAsync(oldPath, newPath, cancellationToken);
        }

        public async Task DeleteFileIfExistsAsync(string remotePath, CancellationToken cancellationToken)
        {
            if (await _client.ExistsAsync(remotePath, cancellationToken).ConfigureAwait(false))
            {
                await _client.DeleteFileAsync(remotePath, cancellationToken).ConfigureAwait(false);
            }
        }

        public Task<bool> ExistsAsync(string remotePath, CancellationToken cancellationToken)
        {
            return _client.ExistsAsync(remotePath, cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            if (_client.IsConnected)
            {
                _client.Disconnect();
            }

            _client.Dispose();
            foreach (IDisposable disposable in _disposables)
            {
                disposable.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }
}
