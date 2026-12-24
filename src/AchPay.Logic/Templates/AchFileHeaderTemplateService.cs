using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;
using AchPay.Logic.Validation;

namespace AchPay.Logic.Templates;

internal sealed class AchFileHeaderTemplateService : IAchFileHeaderTemplateService
{
    private readonly IAchFileHeaderTemplateRepository _fileHeaderRepository;
    private readonly IAchBatchHeaderTemplateRepository _batchHeaderRepository;
    private readonly TimeProvider _timeProvider;

    public AchFileHeaderTemplateService(
        IAchFileHeaderTemplateRepository fileHeaderRepository,
        IAchBatchHeaderTemplateRepository batchHeaderRepository,
        TimeProvider timeProvider)
    {
        _fileHeaderRepository = fileHeaderRepository ?? throw new ArgumentNullException(nameof(fileHeaderRepository));
        _batchHeaderRepository = batchHeaderRepository ?? throw new ArgumentNullException(nameof(batchHeaderRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<AchFileHeaderTemplateRecord> CreateAsync(
        CreateAchFileHeaderTemplateInput input,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        List<BusinessRuleViolation> violations = [];

        if (!NachaFieldValidator.IsValidImmediateDestination(input.ImmediateDestination))
        {
            violations.Add(new BusinessRuleViolation(
                "immediateDestination",
                "INVALID_IMMEDIATE_DESTINATION",
                "Immediate destination must be 10 characters: a leading space followed by a valid 9-digit ABA routing number."));
        }

        if (!NachaFieldValidator.IsValidImmediateOrigin(input.ImmediateOrigin))
        {
            violations.Add(new BusinessRuleViolation(
                "immediateOrigin",
                "INVALID_IMMEDIATE_ORIGIN",
                "Immediate origin must be 10 characters: a leading space or digit followed by 9 digits, and not all zeroes."));
        }

        string destinationName = input.ImmediateDestinationName?.Trim() ?? string.Empty;
        if (destinationName.Length == 0
            || destinationName.Length > NachaTemplateConstants.MaxImmediateDestinationNameLength
            || !NachaFieldValidator.IsPrintableAscii(destinationName))
        {
            violations.Add(new BusinessRuleViolation(
                "immediateDestinationName",
                "INVALID_IMMEDIATE_DESTINATION_NAME",
                $"Immediate destination name must be 1 to {NachaTemplateConstants.MaxImmediateDestinationNameLength} printable US-ASCII characters."));
        }

        string originName = input.ImmediateOriginName?.Trim() ?? string.Empty;
        if (originName.Length == 0
            || originName.Length > NachaTemplateConstants.MaxImmediateOriginNameLength
            || !NachaFieldValidator.IsPrintableAscii(originName))
        {
            violations.Add(new BusinessRuleViolation(
                "immediateOriginName",
                "INVALID_IMMEDIATE_ORIGIN_NAME",
                $"Immediate origin name must be 1 to {NachaTemplateConstants.MaxImmediateOriginNameLength} printable US-ASCII characters."));
        }

        string? referenceCode = string.IsNullOrEmpty(input.ReferenceCode) ? null : input.ReferenceCode;
        if (referenceCode is not null
            && (referenceCode.Length > NachaTemplateConstants.MaxReferenceCodeLength
                || !NachaFieldValidator.IsPrintableAscii(referenceCode)))
        {
            violations.Add(new BusinessRuleViolation(
                "referenceCode",
                "INVALID_REFERENCE_CODE",
                $"Reference code must be {NachaTemplateConstants.MaxReferenceCodeLength} printable US-ASCII characters or fewer."));
        }

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("One or more file header template rules were violated.", violations);
        }

        AchFileHeaderTemplateRecord record = new(
            Guid.NewGuid(),
            input.ImmediateDestination,
            input.ImmediateOrigin,
            destinationName,
            originName,
            referenceCode,
            _timeProvider.GetUtcNow(),
            clientId);

        await _fileHeaderRepository.CreateAsync(record, cancellationToken).ConfigureAwait(false);
        return record;
    }

    public async Task<AchFileHeaderTemplateRecord> GetByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (templateId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested file header template was not found.");
        }

        AchFileHeaderTemplateRecord? record = await _fileHeaderRepository
            .FindByIdAsync(templateId, clientId, cancellationToken)
            .ConfigureAwait(false);

        return record ?? throw new ResourceNotFoundException("The requested file header template was not found.");
    }

    public Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(
        string clientId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _fileHeaderRepository.ListAsync(clientId, pageRequest, cancellationToken);
    }

    public async Task SoftDeleteAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (templateId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested file header template was not found.");
        }

        bool exists = await _fileHeaderRepository
            .ExistsActiveForClientAsync(templateId, clientId, cancellationToken)
            .ConfigureAwait(false);

        if (!exists)
        {
            throw new ResourceNotFoundException("The requested file header template was not found.");
        }

        bool hasActiveChildren = await _batchHeaderRepository
            .HasActiveForFileHeaderTemplateAsync(templateId, clientId, cancellationToken)
            .ConfigureAwait(false);

        if (hasActiveChildren)
        {
            throw new DomainConflictException(
                "Cannot delete file header template while active batch header templates reference it.");
        }

        bool deleted = await _fileHeaderRepository
            .TrySoftDeleteAsync(templateId, clientId, _timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        if (!deleted)
        {
            throw new ResourceNotFoundException("The requested file header template was not found.");
        }
    }
}
