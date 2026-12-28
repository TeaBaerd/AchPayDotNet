using System.Collections.Frozen;
using System.Globalization;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Payments;
using AchPay.Logic.Validation;

namespace AchPay.Logic.Inbound;

internal sealed class NachaInboundFileParser : INachaInboundFileParser
{
    private const int RecordLength = AchFileGenerationConstants.NachaRecordLength;
    private const int BlockingFactor = AchFileGenerationConstants.NachaBlockingFactor;
    private const long EntryHashModulus = AchFileGenerationConstants.EntryHashModulus;

    private static readonly FrozenSet<string> ValidEntryTransactionCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "21", "22", "23", "24", "26", "27", "28", "29",
        "31", "32", "33", "34", "36", "37", "38", "39"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ReturnAndNocTransactionCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "21", "26", "31", "36"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> DebitTransactionCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "26", "27", "28", "29", "36", "37", "38", "39"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ValidServiceClassCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "200", "220", "225"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string PaddingRecord = new('9', RecordLength);

    public NachaInboundParseResult Parse(string rawContent)
    {
        List<BusinessRuleViolation> errors = [];
        if (string.IsNullOrEmpty(rawContent))
        {
            errors.Add(new BusinessRuleViolation("rawContent", "EMPTY_INBOUND_FILE", "Inbound NACHA content cannot be empty."));
            return Fail(errors);
        }

        List<string>? records = SplitRecords(rawContent, errors);
        if (records is null || errors.Count > 0)
        {
            return Fail(errors);
        }

        if (records.Count == 0 || records.Count % BlockingFactor != 0)
        {
            errors.Add(new BusinessRuleViolation(
                "file",
                "INVALID_BLOCKING_FACTOR",
                $"Total record count must be a positive multiple of {BlockingFactor}."));
            return Fail(errors);
        }

        for (int i = 0; i < records.Count; i++)
        {
            string line = records[i];
            if (line.Length != RecordLength)
            {
                errors.Add(new BusinessRuleViolation(
                    $"records[{i}]",
                    "INVALID_RECORD_LENGTH",
                    $"Record at index {i} must be exactly {RecordLength} characters."));
                continue;
            }

            if (!NachaFieldValidator.IsPrintableAscii(line))
            {
                errors.Add(new BusinessRuleViolation(
                    $"records[{i}]",
                    "NON_ASCII_CHARACTER",
                    $"Record at index {i} contains a non-printable US-ASCII character."));
            }
        }

        if (errors.Count > 0)
        {
            return Fail(errors);
        }

        NachaInboundFileHeaderInfo? fileHeader = ParseFileHeader(records[0], errors);
        if (fileHeader is null)
        {
            return Fail(errors);
        }

        int fileControlIndex = FindFileControlIndex(records, errors);
        if (fileControlIndex < 0)
        {
            return Fail(errors);
        }

        int paddingCount = records.Count - 1 - fileControlIndex;
        if (paddingCount < 0 || paddingCount >= BlockingFactor)
        {
            errors.Add(new BusinessRuleViolation(
                "file",
                "INVALID_PADDING_COUNT",
                "File blocking padding must contain between 0 and 9 lines of '9' characters."));
            return Fail(errors);
        }

        for (int p = fileControlIndex + 1; p < records.Count; p++)
        {
            if (!string.Equals(records[p], PaddingRecord, StringComparison.Ordinal))
            {
                errors.Add(new BusinessRuleViolation(
                    $"records[{p}]",
                    "INVALID_PADDING_RECORD",
                    $"Padding record at index {p} must consist solely of '9' characters."));
            }
        }

        List<ParsedInboundReturnEntry> returns = [];
        List<ParsedInboundNocEntry> nocs = [];
        List<ParsedInboundSettlementEntry> settlements = [];

        int index = 1;
        int fileBatchCount = 0;
        int fileEntryAddendaCount = 0;
        long fileEntryHash = 0L;
        long fileTotalDebitCents = 0L;
        long fileTotalCreditCents = 0L;

        while (index < fileControlIndex)
        {
            string batchHeaderLine = records[index];
            if (batchHeaderLine[0] != '5')
            {
                errors.Add(new BusinessRuleViolation(
                    $"records[{index}]",
                    "EXPECTED_BATCH_HEADER",
                    $"Expected batch header record ('5') at index {index}."));
                return Fail(errors);
            }

            BatchHeaderInfo? batchHeader = ParseBatchHeader(batchHeaderLine, index, errors);
            index++;
            if (batchHeader is null)
            {
                return Fail(errors);
            }

            fileBatchCount++;
            bool isCorBatch = string.Equals(batchHeader.StandardEntryClassCode, "COR", StringComparison.Ordinal);

            int batchEntryCount = 0;
            int batchEntryAddendaCount = 0;
            long batchEntryHash = 0L;
            long batchDebitCents = 0L;
            long batchCreditCents = 0L;

            while (index < fileControlIndex && records[index][0] != '8')
            {
                string entryLine = records[index];
                if (entryLine[0] != '6')
                {
                    errors.Add(new BusinessRuleViolation(
                        $"records[{index}]",
                        "EXPECTED_ENTRY_DETAIL",
                        $"Expected entry detail record ('6') at index {index}."));
                    return Fail(errors);
                }

                int entryIndex = index;
                EntryDetailInfo? entry = ParseEntryDetail(entryLine, entryIndex, errors);
                index++;
                if (entry is null)
                {
                    return Fail(errors);
                }

                batchEntryCount++;
                batchEntryAddendaCount++;
                batchEntryHash = (batchEntryHash + entry.RdfiHashValue) % EntryHashModulus;
                if (entry.PaymentDirection == AchPaymentDirection.Debit)
                {
                    batchDebitCents += entry.AmountCents;
                }
                else
                {
                    batchCreditCents += entry.AmountCents;
                }

                List<(int Index, string Line)> addendaLines = [];
                while (index < fileControlIndex && records[index][0] == '7')
                {
                    addendaLines.Add((index, records[index]));
                    batchEntryAddendaCount++;
                    index++;
                }

                if (entry.AddendaIndicator == '0' && addendaLines.Count > 0)
                {
                    errors.Add(new BusinessRuleViolation(
                        $"records[{entryIndex}]",
                        "UNEXPECTED_ADDENDA_RECORD",
                        $"Entry at index {entryIndex} has addenda indicator '0' but includes addenda records."));
                    continue;
                }

                if (entry.AddendaIndicator == '1' && addendaLines.Count == 0)
                {
                    errors.Add(new BusinessRuleViolation(
                        $"records[{entryIndex}]",
                        "MISSING_ADDENDA_RECORD",
                        $"Entry at index {entryIndex} has addenda indicator '1' but is missing addenda records."));
                    continue;
                }

                if (addendaLines.Count > 0)
                {
                    string firstAddendaType = addendaLines[0].Line.Substring(1, 2);
                    if (string.Equals(firstAddendaType, "99", StringComparison.Ordinal))
                    {
                        ParseReturnEntry(batchHeader, entryIndex, entry, addendaLines, isCorBatch, returns, errors);
                    }
                    else if (string.Equals(firstAddendaType, "98", StringComparison.Ordinal))
                    {
                        ParseNocEntry(batchHeader, entryIndex, entry, addendaLines, isCorBatch, nocs, errors);
                    }
                    else if (string.Equals(firstAddendaType, "05", StringComparison.Ordinal))
                    {
                        if (isCorBatch)
                        {
                            errors.Add(new BusinessRuleViolation(
                                $"records[{entryIndex}]",
                                "INVALID_COR_ADDENDA_TYPE",
                                $"COR batch entry at index {entryIndex} must use addenda type '98'."));
                            continue;
                        }

                        ValidatePaymentAddendaLines(entry, addendaLines, errors);
                        settlements.Add(new ParsedInboundSettlementEntry(
                            batchHeader.BatchNumber,
                            batchHeader.StandardEntryClassCode,
                            entry.TransactionCode,
                            entry.PaymentDirection,
                            entry.AmountCents,
                            entry.TraceNumber,
                            batchHeader.EffectiveEntryDate));
                    }
                    else
                    {
                        errors.Add(new BusinessRuleViolation(
                            $"records[{addendaLines[0].Index}]",
                            "UNSUPPORTED_ADDENDA_TYPE",
                            $"Addenda record at index {addendaLines[0].Index} uses an unsupported addenda type code."));
                    }
                }
                else
                {
                    if (isCorBatch)
                    {
                        errors.Add(new BusinessRuleViolation(
                            $"records[{entryIndex}]",
                            "MISSING_COR_ADDENDA",
                            $"COR batch entry at index {entryIndex} requires a '98' NOC addenda record."));
                        continue;
                    }

                    settlements.Add(new ParsedInboundSettlementEntry(
                        batchHeader.BatchNumber,
                        batchHeader.StandardEntryClassCode,
                        entry.TransactionCode,
                        entry.PaymentDirection,
                        entry.AmountCents,
                        entry.TraceNumber,
                        batchHeader.EffectiveEntryDate));
                }
            }

            if (index >= fileControlIndex || records[index][0] != '8')
            {
                errors.Add(new BusinessRuleViolation(
                    $"records[{index}]",
                    "EXPECTED_BATCH_CONTROL",
                    $"Expected batch control record ('8') at index {index}."));
                return Fail(errors);
            }

            if (batchEntryCount == 0)
            {
                errors.Add(new BusinessRuleViolation(
                    $"batch[{fileBatchCount}]",
                    "EMPTY_BATCH",
                    $"Batch {fileBatchCount} must contain at least one entry detail record."));
            }

            ValidateBatchControl(
                records[index],
                index,
                batchHeader,
                batchEntryAddendaCount,
                batchEntryHash,
                batchDebitCents,
                batchCreditCents,
                errors);
            index++;

            fileEntryAddendaCount += batchEntryAddendaCount;
            fileEntryHash = (fileEntryHash + batchEntryHash) % EntryHashModulus;
            fileTotalDebitCents += batchDebitCents;
            fileTotalCreditCents += batchCreditCents;
        }

        if (fileBatchCount == 0)
        {
            errors.Add(new BusinessRuleViolation("file", "EMPTY_FILE_NO_BATCHES", "Inbound NACHA file must contain at least one batch."));
        }

        int expectedBlockCount = records.Count / BlockingFactor;
        NachaInboundFileControlInfo? fileControl = ValidateFileControl(
            records[fileControlIndex],
            fileControlIndex,
            fileBatchCount,
            expectedBlockCount,
            fileEntryAddendaCount,
            fileEntryHash,
            fileTotalDebitCents,
            fileTotalCreditCents,
            errors);

        if (errors.Count > 0 || fileControl is null)
        {
            return Fail(errors);
        }

        AchInboundFileType fileType = DetermineFileType(returns.Count, nocs.Count, settlements.Count);
        return new NachaInboundParseResult(
            IsValid: true,
            fileType,
            fileHeader,
            fileControl,
            returns,
            nocs,
            settlements,
            []);
    }

    private static List<string>? SplitRecords(string rawContent, List<BusinessRuleViolation> errors)
    {
        bool hasLf = rawContent.Contains('\n', StringComparison.Ordinal);
        bool hasCr = rawContent.Contains('\r', StringComparison.Ordinal);

        if (!hasLf && !hasCr)
        {
            if (rawContent.Length % RecordLength != 0)
            {
                errors.Add(new BusinessRuleViolation(
                    "rawContent",
                    "INVALID_UNDELIMITED_LENGTH",
                    $"Un-delimited NACHA content length must be a multiple of {RecordLength} characters."));
                return null;
            }

            int count = rawContent.Length / RecordLength;
            List<string> undelimited = new(count);
            for (int i = 0; i < count; i++)
            {
                undelimited.Add(rawContent.Substring(i * RecordLength, RecordLength));
            }

            return undelimited;
        }

        // Normalize CRLF to LF and reject stray CR characters.
        string normalized = rawContent.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.Contains('\r', StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation(
                "rawContent",
                "INVALID_LINE_ENDING",
                "Inbound NACHA content contains an unsupported carriage return line ending."));
            return null;
        }

        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        if (normalized.Length == 0)
        {
            errors.Add(new BusinessRuleViolation("rawContent", "EMPTY_INBOUND_FILE", "Inbound NACHA content cannot be empty."));
            return null;
        }

        return normalized.Split('\n').ToList();
    }

    private static NachaInboundFileHeaderInfo? ParseFileHeader(string line, List<BusinessRuleViolation> errors)
    {
        if (line[0] != '1')
        {
            errors.Add(new BusinessRuleViolation("records[0]", "INVALID_FILE_HEADER_RECORD_TYPE", "First record must be a File Header ('1')."));
            return null;
        }

        if (!string.Equals(line.Substring(1, 2), "01", StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation("fileHeader.priorityCode", "INVALID_PRIORITY_CODE", "File header priority code must be '01'."));
        }

        string immediateDestination = line.Substring(3, 10);
        string immediateOrigin = line.Substring(13, 10);
        string creationDateText = line.Substring(23, 6);
        string creationTimeRaw = line.Substring(29, 4);
        char modifier = line[33];
        string recordSize = line.Substring(34, 3);
        string blockingFactor = line.Substring(37, 2);
        char formatCode = line[39];

        if (!TryParseNachaDate(creationDateText, out DateOnly fileCreationDate))
        {
            errors.Add(new BusinessRuleViolation("fileHeader.fileCreationDate", "INVALID_FILE_CREATION_DATE", "File creation date must be a valid yyMMdd value."));
        }

        string? fileCreationTime = null;
        if (!string.Equals(creationTimeRaw, "    ", StringComparison.Ordinal))
        {
            if (creationTimeRaw.All(char.IsAsciiDigit)
                && int.TryParse(creationTimeRaw.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int hour)
                && int.TryParse(creationTimeRaw.AsSpan(2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int minute)
                && hour is >= 0 and <= 23
                && minute is >= 0 and <= 59)
            {
                fileCreationTime = creationTimeRaw;
            }
            else
            {
                errors.Add(new BusinessRuleViolation("fileHeader.fileCreationTime", "INVALID_FILE_CREATION_TIME", "File creation time must be valid HHmm digits or spaces."));
            }
        }

        if (!AchFileGenerationConstants.FileIdModifiers.Contains(modifier, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation("fileHeader.fileIdModifier", "INVALID_FILE_ID_MODIFIER", "File ID modifier must be uppercase A-Z or 0-9."));
        }

        if (!string.Equals(recordSize, "094", StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation("fileHeader.recordSize", "INVALID_RECORD_SIZE_FIELD", "File header record size field must be '094'."));
        }

        if (!string.Equals(blockingFactor, "10", StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation("fileHeader.blockingFactor", "INVALID_BLOCKING_FACTOR_FIELD", "File header blocking factor field must be '10'."));
        }

        if (formatCode != '1')
        {
            errors.Add(new BusinessRuleViolation("fileHeader.formatCode", "INVALID_FORMAT_CODE", "File header format code must be '1'."));
        }

        if (errors.Count > 0)
        {
            return null;
        }

        return new NachaInboundFileHeaderInfo(
            immediateDestination,
            immediateOrigin,
            fileCreationDate,
            fileCreationTime,
            modifier.ToString());
    }

    private static int FindFileControlIndex(List<string> records, List<BusinessRuleViolation> errors)
    {
        int foundIndex = -1;
        for (int i = 1; i < records.Count; i++)
        {
            if (records[i][0] == '9' && !string.Equals(records[i], PaddingRecord, StringComparison.Ordinal))
            {
                if (foundIndex >= 0)
                {
                    errors.Add(new BusinessRuleViolation($"records[{i}]", "MULTIPLE_FILE_CONTROL_RECORDS", "Inbound NACHA file must contain exactly one File Control ('9') record."));
                    return -1;
                }

                foundIndex = i;
            }
        }

        if (foundIndex < 0)
        {
            errors.Add(new BusinessRuleViolation("file", "MISSING_FILE_CONTROL", "Inbound NACHA file is missing a File Control ('9') record."));
        }

        return foundIndex;
    }

    private static BatchHeaderInfo? ParseBatchHeader(string line, int index, List<BusinessRuleViolation> errors)
    {
        string serviceClassCode = line.Substring(1, 3);
        string companyId = line.Substring(40, 10);
        string secCode = line.Substring(50, 3);
        string effectiveDateText = line.Substring(69, 6);
        string odfiId = line.Substring(79, 8);
        string batchNumberText = line.Substring(87, 7);

        int initialErrorCount = errors.Count;

        if (!ValidServiceClassCodes.Contains(serviceClassCode))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].serviceClassCode", "INVALID_SERVICE_CLASS_CODE", $"Batch header at index {index} has an invalid service class code."));
        }

        if (!secCode.All(static c => (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].standardEntryClassCode", "INVALID_SEC_CODE", $"Batch header at index {index} has an invalid SEC code."));
        }

        if (!TryParseNachaDate(effectiveDateText, out DateOnly effectiveEntryDate))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].effectiveEntryDate", "INVALID_EFFECTIVE_ENTRY_DATE", $"Batch header at index {index} has an invalid effective entry date."));
        }

        if (!odfiId.All(char.IsAsciiDigit))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].originatingDfiIdentification", "INVALID_ODFI_ID", $"Batch header at index {index} has an invalid ODFI identification."));
        }

        if (!int.TryParse(batchNumberText, NumberStyles.None, CultureInfo.InvariantCulture, out int batchNumber)
            || !batchNumberText.All(char.IsAsciiDigit)
            || batchNumber < 1)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].batchNumber", "INVALID_BATCH_NUMBER", $"Batch header at index {index} has an invalid batch number."));
        }

        if (errors.Count > initialErrorCount)
        {
            return null;
        }

        return new BatchHeaderInfo(serviceClassCode, companyId, secCode, effectiveEntryDate, odfiId, batchNumber);
    }

    private static EntryDetailInfo? ParseEntryDetail(string line, int index, List<BusinessRuleViolation> errors)
    {
        string transactionCode = line.Substring(1, 2);
        string rdfiId = line.Substring(3, 8);
        char checkDigit = line[11];
        string amountText = line.Substring(29, 10);
        char addendaIndicator = line[78];
        string traceNumber = line.Substring(79, 15);

        int initialErrorCount = errors.Count;

        if (!ValidEntryTransactionCodes.Contains(transactionCode))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].transactionCode", "INVALID_TRANSACTION_CODE", $"Entry detail at index {index} has an unsupported transaction code."));
        }

        if (!rdfiId.All(char.IsAsciiDigit) || !char.IsAsciiDigit(checkDigit))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].rdfiIdentification", "INVALID_RDFI_ID", $"Entry detail at index {index} has an invalid RDFI routing identifier."));
        }

        long amountCents = 0;
        if (!amountText.All(char.IsAsciiDigit)
            || !long.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out amountCents))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].amountCents", "INVALID_ENTRY_AMOUNT", $"Entry detail at index {index} has an invalid amount field."));
        }

        if (addendaIndicator != '0' && addendaIndicator != '1')
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].addendaIndicator", "INVALID_ADDENDA_INDICATOR", $"Entry detail at index {index} has an invalid addenda indicator."));
        }

        if (!traceNumber.All(char.IsAsciiDigit))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].traceNumber", "INVALID_TRACE_NUMBER", $"Entry detail at index {index} has an invalid 15-digit trace number."));
        }

        if (errors.Count > initialErrorCount)
        {
            return null;
        }

        long rdfiHashValue = long.Parse(rdfiId, CultureInfo.InvariantCulture);
        AchPaymentDirection direction = DebitTransactionCodes.Contains(transactionCode)
            ? AchPaymentDirection.Debit
            : AchPaymentDirection.Credit;

        return new EntryDetailInfo(transactionCode, rdfiHashValue, amountCents, direction, addendaIndicator, traceNumber);
    }

    private static void ParseReturnEntry(
        BatchHeaderInfo batchHeader,
        int entryIndex,
        EntryDetailInfo entry,
        List<(int Index, string Line)> addendaLines,
        bool isCorBatch,
        List<ParsedInboundReturnEntry> returns,
        List<BusinessRuleViolation> errors)
    {
        if (isCorBatch)
        {
            errors.Add(new BusinessRuleViolation($"records[{entryIndex}]", "RETURN_IN_COR_BATCH", $"Return addenda ('99') is not allowed inside a COR batch (entry index {entryIndex})."));
            return;
        }

        if (addendaLines.Count != 1)
        {
            errors.Add(new BusinessRuleViolation($"records[{entryIndex}]", "INVALID_RETURN_ADDENDA_COUNT", $"Return entry at index {entryIndex} must contain exactly one '99' addenda record."));
            return;
        }

        if (!ReturnAndNocTransactionCodes.Contains(entry.TransactionCode))
        {
            errors.Add(new BusinessRuleViolation($"records[{entryIndex}].transactionCode", "INVALID_RETURN_TRANSACTION_CODE", $"Return entry at index {entryIndex} must use transaction code 21, 26, 31, or 36."));
            return;
        }

        (int addendaIndex, string addenda) = addendaLines[0];
        string returnReasonCode = addenda.Substring(3, 3);
        string originalTraceNumber = addenda.Substring(6, 15);
        string dateOfDeathRaw = addenda.Substring(21, 6);
        string originalRdfiId = addenda.Substring(27, 8);
        string addendaInfoRaw = addenda.Substring(35, 44).Trim();
        string addendaTraceNumber = addenda.Substring(79, 15);

        int initialErrorCount = errors.Count;

        if (!NachaInboundCatalog.TryGetReturnCodeInfo(returnReasonCode, out AchReturnCategory category, out _, out _, out _))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].returnReasonCode", "INVALID_RETURN_REASON_CODE", $"Return addenda at index {addendaIndex} contains an unsupported return reason code."));
        }

        if (!originalTraceNumber.All(char.IsAsciiDigit))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].originalTraceNumber", "INVALID_ORIGINAL_TRACE_NUMBER", $"Return addenda at index {addendaIndex} has an invalid original trace number."));
        }

        DateOnly? dateOfDeath = null;
        if (!string.Equals(dateOfDeathRaw, "      ", StringComparison.Ordinal))
        {
            if (TryParseNachaDate(dateOfDeathRaw, out DateOnly parsedDeathDate))
            {
                dateOfDeath = parsedDeathDate;
            }
            else
            {
                errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].dateOfDeath", "INVALID_DATE_OF_DEATH", $"Return addenda at index {addendaIndex} has an invalid date of death."));
            }
        }

        if (!originalRdfiId.All(char.IsAsciiDigit))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].originalRdfiIdentification", "INVALID_ORIGINAL_RDFI_ID", $"Return addenda at index {addendaIndex} has an invalid original RDFI identification."));
        }

        if (!string.Equals(addendaTraceNumber, entry.TraceNumber, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].traceNumber", "ADDENDA_TRACE_NUMBER_MISMATCH", $"Return addenda at index {addendaIndex} trace number does not match its entry detail record."));
        }

        if (errors.Count > initialErrorCount)
        {
            return;
        }

        returns.Add(new ParsedInboundReturnEntry(
            batchHeader.BatchNumber,
            batchHeader.StandardEntryClassCode,
            entry.TransactionCode,
            entry.PaymentDirection,
            entry.AmountCents,
            returnReasonCode,
            category,
            originalTraceNumber,
            entry.TraceNumber,
            dateOfDeath,
            originalRdfiId,
            string.IsNullOrEmpty(addendaInfoRaw) ? null : addendaInfoRaw));
    }

    private static void ParseNocEntry(
        BatchHeaderInfo batchHeader,
        int entryIndex,
        EntryDetailInfo entry,
        List<(int Index, string Line)> addendaLines,
        bool isCorBatch,
        List<ParsedInboundNocEntry> nocs,
        List<BusinessRuleViolation> errors)
    {
        if (!isCorBatch)
        {
            errors.Add(new BusinessRuleViolation($"records[{entryIndex}]", "NOC_REQUIRES_COR_BATCH", $"NOC addenda ('98') at entry index {entryIndex} must be inside a COR batch."));
            return;
        }

        if (entry.AmountCents != 0)
        {
            errors.Add(new BusinessRuleViolation($"records[{entryIndex}].amountCents", "NOC_MUST_BE_ZERO_DOLLAR", $"COR NOC entry at index {entryIndex} must have a zero dollar amount."));
            return;
        }

        if (addendaLines.Count != 1)
        {
            errors.Add(new BusinessRuleViolation($"records[{entryIndex}]", "INVALID_NOC_ADDENDA_COUNT", $"NOC entry at index {entryIndex} must contain exactly one '98' addenda record."));
            return;
        }

        if (!ReturnAndNocTransactionCodes.Contains(entry.TransactionCode))
        {
            errors.Add(new BusinessRuleViolation($"records[{entryIndex}].transactionCode", "INVALID_NOC_TRANSACTION_CODE", $"NOC entry at index {entryIndex} must use transaction code 21, 26, 31, or 36."));
            return;
        }

        (int addendaIndex, string addenda) = addendaLines[0];
        string changeCode = addenda.Substring(3, 3);
        string originalTraceNumber = addenda.Substring(6, 15);
        string originalRdfiId = addenda.Substring(27, 8);
        string rawCorrectedData = addenda.Substring(35, 29);
        string addendaTraceNumber = addenda.Substring(79, 15);

        int initialErrorCount = errors.Count;

        if (!NachaInboundCatalog.TryParseNocCorrectedData(changeCode, rawCorrectedData, out _, out string? nocErrorCode))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].correctedData", nocErrorCode ?? "INVALID_NOC_CORRECTED_DATA", $"NOC addenda at index {addendaIndex} contains invalid corrected data for its change code."));
        }

        if (!originalTraceNumber.All(char.IsAsciiDigit))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].originalTraceNumber", "INVALID_ORIGINAL_TRACE_NUMBER", $"NOC addenda at index {addendaIndex} has an invalid original trace number."));
        }

        if (!originalRdfiId.All(char.IsAsciiDigit))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].originalRdfiIdentification", "INVALID_ORIGINAL_RDFI_ID", $"NOC addenda at index {addendaIndex} has an invalid original RDFI identification."));
        }

        if (!string.Equals(addendaTraceNumber, entry.TraceNumber, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation($"records[{addendaIndex}].traceNumber", "ADDENDA_TRACE_NUMBER_MISMATCH", $"NOC addenda at index {addendaIndex} trace number does not match its entry detail record."));
        }

        if (errors.Count > initialErrorCount)
        {
            return;
        }

        nocs.Add(new ParsedInboundNocEntry(
            batchHeader.BatchNumber,
            entry.TransactionCode,
            changeCode,
            originalTraceNumber,
            entry.TraceNumber,
            originalRdfiId,
            rawCorrectedData));
    }

    private static void ValidatePaymentAddendaLines(
        EntryDetailInfo entry,
        List<(int Index, string Line)> addendaLines,
        List<BusinessRuleViolation> errors)
    {
        string expectedSuffix = entry.TraceNumber[8..];
        foreach ((int lineIndex, string line) in addendaLines)
        {
            string typeCode = line.Substring(1, 2);
            if (!string.Equals(typeCode, "05", StringComparison.Ordinal))
            {
                errors.Add(new BusinessRuleViolation($"records[{lineIndex}].addendaTypeCode", "MIXED_ADDENDA_TYPES", $"Entry addenda at index {lineIndex} mixes incompatible addenda types."));
                continue;
            }

            string sequenceText = line.Substring(83, 4);
            string traceSuffix = line.Substring(87, 7);
            if (!sequenceText.All(char.IsAsciiDigit))
            {
                errors.Add(new BusinessRuleViolation($"records[{lineIndex}].sequenceNumber", "INVALID_ADDENDA_SEQUENCE", $"Addenda record at index {lineIndex} has an invalid sequence number."));
            }

            if (!string.Equals(traceSuffix, expectedSuffix, StringComparison.Ordinal))
            {
                errors.Add(new BusinessRuleViolation($"records[{lineIndex}].traceSuffix", "ADDENDA_TRACE_NUMBER_MISMATCH", $"Addenda record at index {lineIndex} entry detail sequence does not match its entry trace number."));
            }
        }
    }

    private static void ValidateBatchControl(
        string line,
        int index,
        BatchHeaderInfo batchHeader,
        int computedEntryAddendaCount,
        long computedEntryHash,
        long computedDebitCents,
        long computedCreditCents,
        List<BusinessRuleViolation> errors)
    {
        string serviceClassCode = line.Substring(1, 3);
        string entryAddendaCountText = line.Substring(4, 6);
        string entryHashText = line.Substring(10, 10);
        string totalDebitText = line.Substring(20, 12);
        string totalCreditText = line.Substring(32, 12);
        string companyId = line.Substring(44, 10);
        string odfiId = line.Substring(79, 8);
        string batchNumberText = line.Substring(87, 7);

        if (!string.Equals(serviceClassCode, batchHeader.ServiceClassCode, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].serviceClassCode", "BATCH_SERVICE_CLASS_MISMATCH", $"Batch control at index {index} service class code does not match batch header."));
        }

        if (!string.Equals(companyId, batchHeader.CompanyIdentification, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].companyIdentification", "BATCH_COMPANY_ID_MISMATCH", $"Batch control at index {index} company ID does not match batch header."));
        }

        if (!string.Equals(odfiId, batchHeader.OriginatingDfiIdentification, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].originatingDfiIdentification", "BATCH_ODFI_MISMATCH", $"Batch control at index {index} ODFI ID does not match batch header."));
        }

        if (!int.TryParse(batchNumberText, NumberStyles.None, CultureInfo.InvariantCulture, out int controlBatchNumber)
            || !batchNumberText.All(char.IsAsciiDigit)
            || controlBatchNumber != batchHeader.BatchNumber)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].batchNumber", "BATCH_NUMBER_MISMATCH", $"Batch control at index {index} batch number does not match batch header."));
        }

        if (!entryAddendaCountText.All(char.IsAsciiDigit)
            || !int.TryParse(entryAddendaCountText, NumberStyles.None, CultureInfo.InvariantCulture, out int controlEntryAddendaCount)
            || controlEntryAddendaCount != computedEntryAddendaCount)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].entryAddendaCount", "BATCH_ENTRY_COUNT_MISMATCH", $"Batch control at index {index} entry/addenda count does not match computed batch total."));
        }

        string expectedHashText = computedEntryHash.ToString("D10", CultureInfo.InvariantCulture);
        if (!entryHashText.All(char.IsAsciiDigit) || !string.Equals(entryHashText, expectedHashText, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].entryHash", "BATCH_ENTRY_HASH_MISMATCH", $"Batch control at index {index} entry hash does not match computed Mod-10^10 hash."));
        }

        if (!totalDebitText.All(char.IsAsciiDigit)
            || !long.TryParse(totalDebitText, NumberStyles.None, CultureInfo.InvariantCulture, out long controlDebitCents)
            || controlDebitCents != computedDebitCents)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].totalDebitCents", "BATCH_DEBIT_TOTAL_MISMATCH", $"Batch control at index {index} debit total does not match computed batch debit total."));
        }

        if (!totalCreditText.All(char.IsAsciiDigit)
            || !long.TryParse(totalCreditText, NumberStyles.None, CultureInfo.InvariantCulture, out long controlCreditCents)
            || controlCreditCents != computedCreditCents)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].totalCreditCents", "BATCH_CREDIT_TOTAL_MISMATCH", $"Batch control at index {index} credit total does not match computed batch credit total."));
        }

        if (string.Equals(batchHeader.ServiceClassCode, "220", StringComparison.Ordinal) && computedDebitCents > 0)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].serviceClassCode", "SERVICE_CLASS_DEBIT_NOT_ALLOWED", $"Batch {batchHeader.BatchNumber} specifies credits-only (220) but contains non-zero debit entries."));
        }

        if (string.Equals(batchHeader.ServiceClassCode, "225", StringComparison.Ordinal) && computedCreditCents > 0)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].serviceClassCode", "SERVICE_CLASS_CREDIT_NOT_ALLOWED", $"Batch {batchHeader.BatchNumber} specifies debits-only (225) but contains non-zero credit entries."));
        }
    }

    private static NachaInboundFileControlInfo? ValidateFileControl(
        string line,
        int index,
        int computedBatchCount,
        int computedBlockCount,
        int computedEntryAddendaCount,
        long computedEntryHash,
        long computedDebitCents,
        long computedCreditCents,
        List<BusinessRuleViolation> errors)
    {
        string batchCountText = line.Substring(1, 6);
        string blockCountText = line.Substring(7, 6);
        string entryAddendaCountText = line.Substring(13, 8);
        string entryHashText = line.Substring(21, 10);
        string totalDebitText = line.Substring(31, 12);
        string totalCreditText = line.Substring(43, 12);

        int initialErrorCount = errors.Count;

        int controlBatchCount = 0;
        if (!batchCountText.All(char.IsAsciiDigit)
            || !int.TryParse(batchCountText, NumberStyles.None, CultureInfo.InvariantCulture, out controlBatchCount)
            || controlBatchCount != computedBatchCount)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].batchCount", "FILE_BATCH_COUNT_MISMATCH", "File control batch count does not match computed batch count."));
        }

        int controlBlockCount = 0;
        if (!blockCountText.All(char.IsAsciiDigit)
            || !int.TryParse(blockCountText, NumberStyles.None, CultureInfo.InvariantCulture, out controlBlockCount)
            || controlBlockCount != computedBlockCount)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].blockCount", "FILE_BLOCK_COUNT_MISMATCH", "File control block count does not match computed block count."));
        }

        int controlEntryAddendaCount = 0;
        if (!entryAddendaCountText.All(char.IsAsciiDigit)
            || !int.TryParse(entryAddendaCountText, NumberStyles.None, CultureInfo.InvariantCulture, out controlEntryAddendaCount)
            || controlEntryAddendaCount != computedEntryAddendaCount)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].entryAddendaCount", "FILE_ENTRY_COUNT_MISMATCH", "File control entry/addenda count does not match computed file total."));
        }

        string expectedHashText = computedEntryHash.ToString("D10", CultureInfo.InvariantCulture);
        if (!entryHashText.All(char.IsAsciiDigit) || !string.Equals(entryHashText, expectedHashText, StringComparison.Ordinal))
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].entryHash", "FILE_ENTRY_HASH_MISMATCH", "File control entry hash does not match computed Mod-10^10 hash."));
        }

        long controlDebitCents = 0;
        if (!totalDebitText.All(char.IsAsciiDigit)
            || !long.TryParse(totalDebitText, NumberStyles.None, CultureInfo.InvariantCulture, out controlDebitCents)
            || controlDebitCents != computedDebitCents)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].totalDebitCents", "FILE_DEBIT_TOTAL_MISMATCH", "File control debit total does not match computed file debit total."));
        }

        long controlCreditCents = 0;
        if (!totalCreditText.All(char.IsAsciiDigit)
            || !long.TryParse(totalCreditText, NumberStyles.None, CultureInfo.InvariantCulture, out controlCreditCents)
            || controlCreditCents != computedCreditCents)
        {
            errors.Add(new BusinessRuleViolation($"records[{index}].totalCreditCents", "FILE_CREDIT_TOTAL_MISMATCH", "File control credit total does not match computed file credit total."));
        }

        if (errors.Count > initialErrorCount)
        {
            return null;
        }

        return new NachaInboundFileControlInfo(
            controlBatchCount,
            controlBlockCount,
            controlEntryAddendaCount,
            expectedHashText,
            controlDebitCents,
            controlCreditCents);
    }

    private static AchInboundFileType DetermineFileType(int returnCount, int nocCount, int settlementCount)
    {
        int categories = (returnCount > 0 ? 1 : 0) + (nocCount > 0 ? 1 : 0) + (settlementCount > 0 ? 1 : 0);
        if (categories > 1)
        {
            return AchInboundFileType.Mixed;
        }

        if (returnCount > 0)
        {
            return AchInboundFileType.Return;
        }

        if (nocCount > 0)
        {
            return AchInboundFileType.Noc;
        }

        if (settlementCount > 0)
        {
            return AchInboundFileType.Settlement;
        }

        return AchInboundFileType.Unknown;
    }

    private static bool TryParseNachaDate(string value, out DateOnly result)
    {
        result = default;
        if (value.Length != 6 || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        return DateOnly.TryParseExact(value, "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
    }

    private static NachaInboundParseResult Fail(IReadOnlyList<BusinessRuleViolation> errors)
    {
        return new NachaInboundParseResult(
            IsValid: false,
            AchInboundFileType.Unknown,
            FileHeader: null,
            FileControl: null,
            [],
            [],
            [],
            errors);
    }

    private sealed record BatchHeaderInfo(
        string ServiceClassCode,
        string CompanyIdentification,
        string StandardEntryClassCode,
        DateOnly EffectiveEntryDate,
        string OriginatingDfiIdentification,
        int BatchNumber);

    private sealed record EntryDetailInfo(
        string TransactionCode,
        long RdfiHashValue,
        long AmountCents,
        AchPaymentDirection PaymentDirection,
        char AddendaIndicator,
        string TraceNumber);
}
