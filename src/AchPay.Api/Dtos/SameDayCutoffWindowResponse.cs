namespace AchPay.Api.Dtos;

public sealed record SameDayCutoffWindowResponse(
    int WindowNumber,
    string CutoffTimeEastern,
    DateTimeOffset CutoffTimeUtc,
    bool Passed);
