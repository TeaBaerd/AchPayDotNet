namespace AchPay.Abstractions.Calendar;

public sealed record SameDayCutoffWindow(
    int WindowNumber,
    TimeOnly CutoffTimeEastern,
    DateTimeOffset CutoffTimeUtc,
    bool Passed);
