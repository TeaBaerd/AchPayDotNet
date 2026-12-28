namespace AchPay.Logic.Transmissions.Transports;

internal interface ISftpSession : IAsyncDisposable
{
    Task UploadFileAsync(Stream content, string remotePath, CancellationToken cancellationToken);

    Task RenameFileAsync(string oldPath, string newPath, CancellationToken cancellationToken);

    Task DeleteFileIfExistsAsync(string remotePath, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(string remotePath, CancellationToken cancellationToken);
}

internal interface ISftpSessionFactory
{
    Task<ISftpSession> ConnectAsync(CancellationToken cancellationToken);
}
