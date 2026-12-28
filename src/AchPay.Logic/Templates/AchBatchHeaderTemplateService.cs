using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;
using AchPay.Logic.Validation;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Templates;

internal sealed class AchBatchHeaderTemplateService : IAchBatchHeaderTemplateService
{
    private readonly IAchBatchHeaderTemplateRepository _batchHeaderRepository;
    private readonly IAchFileHeaderTemplateRepository _fileHeaderRepository;
    private readonly TimeProvider _timeProvider;
    private readonly AchBusinessRulesOptions _businessRulesOptions;

    public AchBatchHeaderTemplateService(
        IAchBatchHeaderTemplateRepository batchHeaderRepository,
        IAchFileHeaderTemplateRepository fileHeaderRepository,
        TimeProvider timeProvider,
        IOptions<AchBusinessRulesOptions>? businessRulesOptions = null)
    {
        _batchHeaderRepository = batchHeaderRepository ?? throw new ArgumentNullException(nameof(batchHeaderRepository));
        _fileHeaderRepository = fileHeaderRepository ?? throw new ArgumentNullException(nameof(fileHeaderRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _businessRulesOptions = businessRulesOptions?.Value ?? new AchBusinessRulesOptions();
    }

    public async Task<AchBatchHeaderTemplateRecord> CreateAsync(
        CreateAchBatchHeaderTemplateInput input,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        List<BusinessRuleViolation> violations = [];

        if (input.AchFileHeaderTemplateId == Guid.Empty)
        {
            violations.Add(new BusinessRuleViolation(
                "achFileHeaderTemplateId",
                "INVALID_FILE_HEADER_TEMPLATE_ID",
                "File header template ID must be a non-empty GUID."));
        }

        if (string.IsNullOrEmpty(input.ServiceClassCode)
            || !NachaTemplateConstants.ValidServiceClassCodes.Contains(input.ServiceClassCode))
        {
            violations.Add(new BusinessRuleViolation(
                "serviceClassCode",
                "INVALID_SERVICE_CLASS_CODE",
                "Service class code must be 200, 220, or 225."));
        }

        if (string.IsNullOrWhiteSpace(input.CompanyName)
            || input.CompanyName.Length > NachaTemplateConstants.MaxCompanyNameLength
            || !NachaFieldValidator.IsPrintableAscii(input.CompanyName))
        {
            violations.Add(new BusinessRuleViolation(
                "companyName",
                "INVALID_COMPANY_NAME",
                $"Company name must be 1 to {NachaTemplateConstants.MaxCompanyNameLength} printable US-ASCII characters."));
        }

        string? companyDiscretionaryData = string.IsNullOrEmpty(input.CompanyDiscretionaryData)
            ? null
            : input.CompanyDiscretionaryData;
        if (companyDiscretionaryData is not null
            && (companyDiscretionaryData.Length > NachaTemplateConstants.MaxCompanyDiscretionaryDataLength
                || !NachaFieldValidator.IsPrintableAscii(companyDiscretionaryData)))
        {
            violations.Add(new BusinessRuleViolation(
                "companyDiscretionaryData",
                "INVALID_COMPANY_DISCRETIONARY_DATA",
                $"Company discretionary data must be {NachaTemplateConstants.MaxCompanyDiscretionaryDataLength} printable US-ASCII characters or fewer."));
        }

        if (string.IsNullOrWhiteSpace(input.CompanyIdentification)
            || input.CompanyIdentification.Length > NachaTemplateConstants.MaxCompanyIdentificationLength
            || !NachaFieldValidator.IsPrintableAscii(input.CompanyIdentification))
        {
            violations.Add(new BusinessRuleViolation(
                "companyIdentification",
                "INVALID_COMPANY_IDENTIFICATION",
                $"Company identification must be 1 to {NachaTemplateConstants.MaxCompanyIdentificationLength} printable US-ASCII characters."));
        }

        bool isIat = string.Equals(input.StandardEntryClassCode, "IAT", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(input.StandardEntryClassCode)
            || (isIat && !_businessRulesOptions.EnableIatOrigination)
            || (!isIat && !NachaTemplateConstants.SupportedStandardEntryClassCodes.Contains(input.StandardEntryClassCode)))
        {
            violations.Add(new BusinessRuleViolation(
                "standardEntryClassCode",
                "UNSUPPORTED_SEC",
                isIat
                    ? "IAT origination is rejected because full IAT Record Type 5 and 710-716 generation is not enabled."
                    : "Standard entry class code is unsupported. Use one of: PPD, CCD, WEB, TEL, CTX, ARC, BOC, POP, RCK, CIE."));
        }

        if (string.IsNullOrWhiteSpace(input.CompanyEntryDescription)
            || input.CompanyEntryDescription.Length > NachaTemplateConstants.MaxCompanyEntryDescriptionLength
            || !NachaFieldValidator.IsPrintableAscii(input.CompanyEntryDescription))
        {
            violations.Add(new BusinessRuleViolation(
                "companyEntryDescription",
                "INVALID_COMPANY_ENTRY_DESCRIPTION",
                $"Company entry description must be 1 to {NachaTemplateConstants.MaxCompanyEntryDescriptionLength} printable US-ASCII characters."));
        }

        string? companyDescriptiveDate = string.IsNullOrEmpty(input.CompanyDescriptiveDate)
            ? null
            : input.CompanyDescriptiveDate;
        if (companyDescriptiveDate is not null
            && (companyDescriptiveDate.Length > NachaTemplateConstants.MaxCompanyDescriptiveDateLength
                || !NachaFieldValidator.IsPrintableAscii(companyDescriptiveDate)))
        {
            violations.Add(new BusinessRuleViolation(
                "companyDescriptiveDate",
                "INVALID_COMPANY_DESCRIPTIVE_DATE",
                $"Company descriptive date must be {NachaTemplateConstants.MaxCompanyDescriptiveDateLength} printable US-ASCII characters or fewer."));
        }

        if (!NachaFieldValidator.IsValidOriginatingDfiIdentification(input.OriginatingDfiIdentification))
        {
            violations.Add(new BusinessRuleViolation(
                "originatingDfiIdentification",
                "INVALID_ORIGINATING_DFI_IDENTIFICATION",
                "Originating DFI identification must be 8 ASCII digits and not all zeroes."));
        }

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("One or more batch header template rules were violated.", violations);
        }

        bool parentExists = await _fileHeaderRepository
            .ExistsActiveForClientAsync(input.AchFileHeaderTemplateId, clientId, cancellationToken)
            .ConfigureAwait(false);

        if (!parentExists)
        {
            throw new ResourceNotFoundException("The referenced file header template was not found.");
        }

        AchBatchHeaderTemplateRecord record = new(
            Guid.NewGuid(),
            input.AchFileHeaderTemplateId,
            input.ServiceClassCode,
            input.CompanyName,
            companyDiscretionaryData,
            input.CompanyIdentification,
            input.StandardEntryClassCode,
            input.CompanyEntryDescription,
            companyDescriptiveDate,
            input.OriginatingDfiIdentification,
            _timeProvider.GetUtcNow(),
            clientId);

        await _batchHeaderRepository.CreateAsync(record, cancellationToken).ConfigureAwait(false);
        return record;
    }

    public async Task<AchBatchHeaderTemplateRecord> GetByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (templateId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested batch header template was not found.");
        }

        AchBatchHeaderTemplateRecord? record = await _batchHeaderRepository
            .FindByIdAsync(templateId, clientId, cancellationToken)
            .ConfigureAwait(false);

        return record ?? throw new ResourceNotFoundException("The requested batch header template was not found.");
    }

    public Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(
        string clientId,
        Guid? fileHeaderTemplateId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _batchHeaderRepository.ListAsync(clientId, fileHeaderTemplateId, pageRequest, cancellationToken);
    }

    public async Task SoftDeleteAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (templateId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested batch header template was not found.");
        }

        bool deleted = await _batchHeaderRepository
            .TrySoftDeleteAsync(templateId, clientId, _timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        if (!deleted)
        {
            throw new ResourceNotFoundException("The requested batch header template was not found.");
        }
    }
}
