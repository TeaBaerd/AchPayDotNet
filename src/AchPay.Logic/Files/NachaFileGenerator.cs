using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;

namespace AchPay.Logic.Files;

internal sealed class NachaFileGenerator
{
    private const int RecordLength = AchFileGenerationConstants.NachaRecordLength;
    private const int BlockingFactor = AchFileGenerationConstants.NachaBlockingFactor;
    private const long EntryHashModulus = AchFileGenerationConstants.EntryHashModulus;
    private const byte SpaceByte = 0x20;
    private const byte LineFeedByte = 0x0A;
    private const byte NineByte = (byte)'9';

    private readonly IAeadEncryptionService _encryptionService;

    public NachaFileGenerator(IAeadEncryptionService encryptionService)
    {
        _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
    }

    public async Task<NachaGeneratedFileOutput> GenerateAsync(
        NachaFileGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.FileHeaderTemplate);
        ArgumentNullException.ThrowIfNull(request.Batches);
        ArgumentNullException.ThrowIfNull(request.EncryptedTokens);

        if (request.Batches.Count == 0)
        {
            throw new ArgumentException("At least one batch is required to generate a NACHA file.", nameof(request));
        }

        if (request.Batches.Count > AchFileGenerationConstants.MaxBatchCountPerFile)
        {
            throw new BusinessRuleViolationException(
                "NACHA file batch limit exceeded.",
                [
                    new BusinessRuleViolation(
                        "batches",
                        "NACHA_FILE_BATCH_COUNT_EXCEEDED",
                        "File exceeds the NACHA 6-digit batch count limit.")
                ]);
        }

        if (string.IsNullOrEmpty(request.FileIdModifier)
            || request.FileIdModifier.Length != 1
            || !AchFileGenerationConstants.FileIdModifiers.Contains(request.FileIdModifier[0], StringComparison.Ordinal))
        {
            throw new ArgumentException("FileIdModifier must be a single uppercase A-Z or 0-9 character.", nameof(request));
        }

        if (string.IsNullOrEmpty(request.FileCreationTime)
            || request.FileCreationTime.Length != AchFileGenerationConstants.FileCreationTimeLength
            || !request.FileCreationTime.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("FileCreationTime must be exactly 4 ASCII digits (HHmm).", nameof(request));
        }

        int totalEntryAndAddendaCount = 0;
        int unpaddedLines = 2; // File Header (1) + File Control (9)

        foreach (NachaBatchGenerationInput batch in request.Batches)
        {
            if (string.Equals(batch.BatchHeaderTemplate.StandardEntryClassCode, "IAT", StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessRuleViolationException(
                    "Unsupported SEC code.",
                    [
                        new BusinessRuleViolation(
                            "standardEntryClassCode",
                            "UNSUPPORTED_SEC",
                            "IAT file generation is not supported.")
                    ]);
            }

            if (batch.Entries.Count == 0)
            {
                throw new ArgumentException("Each batch must contain at least one payment entry.", nameof(request));
            }

            int batchEntryAndAddenda = 0;
            foreach (NachaEntryGenerationInput entry in batch.Entries)
            {
                if (entry.TraceNumber.Length != AchFileGenerationConstants.TraceNumberLength
                    || !entry.TraceNumber.All(char.IsAsciiDigit))
                {
                    throw new ArgumentException("Trace number must be exactly 15 ASCII digits.", nameof(request));
                }

                batchEntryAndAddenda += 1 + entry.Payment.Addenda.Count;
            }

            totalEntryAndAddendaCount += batchEntryAndAddenda;
            unpaddedLines += 2 + batchEntryAndAddenda; // Batch Header (5) + Batch Control (8) + entries/addenda
        }

        int paddingLines = (BlockingFactor - (unpaddedLines % BlockingFactor)) % BlockingFactor;
        int totalLines = unpaddedLines + paddingLines;
        int blockCount = totalLines / BlockingFactor;
        int bufferSize = (totalLines * RecordLength) + (totalLines - 1);

        byte[] buffer = new byte[bufferSize];
        Array.Fill(buffer, SpaceByte);

        try
        {
            int lineIndex = 0;
            WriteFileHeaderRecord(GetRecordSpan(buffer, lineIndex++), request);

            long fileEntryHash = 0L;
            long fileTotalDebitCents = 0L;
            long fileTotalCreditCents = 0L;
            List<NachaBatchControlSummary> batchSummaries = new(request.Batches.Count);

            foreach (NachaBatchGenerationInput batch in request.Batches)
            {
                WriteBatchHeaderRecord(GetRecordSpan(buffer, lineIndex++), batch);

                bool isCtx = string.Equals(batch.BatchHeaderTemplate.StandardEntryClassCode, "CTX", StringComparison.Ordinal);
                int batchEntryAddendaCount = 0;
                long batchEntryHash = 0L;
                long batchDebitCents = 0L;
                long batchCreditCents = 0L;

                foreach (NachaEntryGenerationInput entry in batch.Entries)
                {
                    if (!request.EncryptedTokens.TryGetValue(entry.Payment.AccountTokenId, out AccountTokenEncryptedRecord? token))
                    {
                        throw new InvalidOperationException("Encrypted account token was not provided for a payment entry.");
                    }

                    ValidateRoutingNumber(token.RoutingNumber);

                    AeadContext context = new(AeadDomains.AchAccountToken, token.Id.ToString("D"));
                    EncryptedPayload encryptedPayload = new(token.AccountNumberEncrypted, token.EncryptionKeyVersion);
                    byte[] accountBytes = await _encryptionService
                        .DecryptAsync(encryptedPayload, context, cancellationToken)
                        .ConfigureAwait(false);

                    try
                    {
                        ValidateDecryptedAccountBytes(accountBytes);
                        WriteEntryDetailRecord(
                            GetRecordSpan(buffer, lineIndex++),
                            entry,
                            token.RoutingNumber,
                            accountBytes,
                            isCtx);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(accountBytes);
                    }

                    long routingPrefix = long.Parse(token.RoutingNumber.AsSpan(0, 8), CultureInfo.InvariantCulture);
                    batchEntryHash = (batchEntryHash + routingPrefix) % EntryHashModulus;
                    batchEntryAddendaCount++;

                    if (entry.Payment.Direction == AchPaymentDirection.Debit)
                    {
                        batchDebitCents += entry.Payment.AmountCents;
                    }
                    else
                    {
                        batchCreditCents += entry.Payment.AmountCents;
                    }

                    IReadOnlyList<AchPaymentAddendaRecord> orderedAddenda = entry.Payment.Addenda
                        .OrderBy(static a => a.SequenceNumber)
                        .ToArray();

                    string traceSuffix = entry.TraceNumber[8..];
                    foreach (AchPaymentAddendaRecord addenda in orderedAddenda)
                    {
                        WriteAddendaRecord(GetRecordSpan(buffer, lineIndex++), addenda, traceSuffix);
                        batchEntryAddendaCount++;
                    }
                }

                string batchEntryHashText = batchEntryHash.ToString("D10", CultureInfo.InvariantCulture);
                WriteBatchControlRecord(
                    GetRecordSpan(buffer, lineIndex++),
                    batch,
                    batchEntryAddendaCount,
                    batchEntryHashText,
                    batchDebitCents,
                    batchCreditCents);

                fileEntryHash = (fileEntryHash + batchEntryHash) % EntryHashModulus;
                fileTotalDebitCents += batchDebitCents;
                fileTotalCreditCents += batchCreditCents;

                batchSummaries.Add(new NachaBatchControlSummary(
                    batch.BatchId,
                    batch.BatchNumber,
                    batch.Entries.Count,
                    batchEntryAddendaCount,
                    batchEntryHashText,
                    batchDebitCents,
                    batchCreditCents));
            }

            string fileEntryHashText = fileEntryHash.ToString("D10", CultureInfo.InvariantCulture);
            WriteFileControlRecord(
                GetRecordSpan(buffer, lineIndex++),
                request.Batches.Count,
                blockCount,
                totalEntryAndAddendaCount,
                fileEntryHashText,
                fileTotalDebitCents,
                fileTotalCreditCents);

            for (int p = 0; p < paddingLines; p++)
            {
                GetRecordSpan(buffer, lineIndex++).Fill(NineByte);
            }

            // Insert LF separators between records (no trailing empty line).
            for (int i = 0; i < totalLines - 1; i++)
            {
                buffer[(i * (RecordLength + 1)) + RecordLength] = LineFeedByte;
            }

            VerifyGeneratedBuffer(buffer, totalLines);

            return new NachaGeneratedFileOutput(
                buffer,
                request.Batches.Count,
                blockCount,
                totalEntryAndAddendaCount,
                fileEntryHashText,
                fileTotalDebitCents,
                fileTotalCreditCents,
                totalLines,
                batchSummaries);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(buffer);
            throw;
        }
    }

    private static Span<byte> GetRecordSpan(byte[] buffer, int lineIndex)
    {
        return buffer.AsSpan(lineIndex * (RecordLength + 1), RecordLength);
    }

    private static void WriteFileHeaderRecord(Span<byte> record, NachaFileGenerationRequest request)
    {
        AchFileHeaderTemplateRecord tpl = request.FileHeaderTemplate;
        record[0] = (byte)'1';
        WriteExactAscii(record.Slice(1, 2), "01", "priorityCode");
        WriteExactAscii(record.Slice(3, 10), tpl.ImmediateDestination, "immediateDestination");
        WriteExactAscii(record.Slice(13, 10), tpl.ImmediateOrigin, "immediateOrigin");
        WriteExactAscii(record.Slice(23, 6), request.FileCreationDate.ToString("yyMMdd", CultureInfo.InvariantCulture), "fileCreationDate");
        WriteExactAscii(record.Slice(29, 4), request.FileCreationTime, "fileCreationTime");
        record[33] = (byte)request.FileIdModifier[0];
        WriteExactAscii(record.Slice(34, 3), "094", "recordSize");
        WriteExactAscii(record.Slice(37, 2), "10", "blockingFactor");
        record[39] = (byte)'1';
        WritePaddedAscii(record.Slice(40, 23), tpl.ImmediateDestinationName, "immediateDestinationName");
        WritePaddedAscii(record.Slice(63, 23), tpl.ImmediateOriginName, "immediateOriginName");
        WritePaddedAscii(record.Slice(86, 8), tpl.ReferenceCode, "referenceCode");
    }

    private static void WriteBatchHeaderRecord(Span<byte> record, NachaBatchGenerationInput batch)
    {
        AchBatchHeaderTemplateRecord tpl = batch.BatchHeaderTemplate;
        record[0] = (byte)'5';
        WriteExactAscii(record.Slice(1, 3), tpl.ServiceClassCode, "serviceClassCode");
        WritePaddedAscii(record.Slice(4, 16), tpl.CompanyName, "companyName");
        WritePaddedAscii(record.Slice(20, 20), tpl.CompanyDiscretionaryData, "companyDiscretionaryData");
        WritePaddedAscii(record.Slice(40, 10), tpl.CompanyIdentification, "companyIdentification");
        WriteExactAscii(record.Slice(50, 3), tpl.StandardEntryClassCode, "standardEntryClassCode");
        WritePaddedAscii(record.Slice(53, 10), tpl.CompanyEntryDescription, "companyEntryDescription");
        WritePaddedAscii(record.Slice(63, 6), tpl.CompanyDescriptiveDate, "companyDescriptiveDate");
        WriteExactAscii(record.Slice(69, 6), batch.EffectiveEntryDate.ToString("yyMMdd", CultureInfo.InvariantCulture), "effectiveEntryDate");
        // Positions 75..77 remain spaces (Settlement Date).
        record[78] = (byte)'1';
        WriteExactAscii(record.Slice(79, 8), tpl.OriginatingDfiIdentification, "originatingDfiIdentification");
        WriteExactAscii(record.Slice(87, 7), batch.BatchNumber.ToString("D7", CultureInfo.InvariantCulture), "batchNumber");
    }

    private static void WriteEntryDetailRecord(
        Span<byte> record,
        NachaEntryGenerationInput entry,
        string routingNumber,
        ReadOnlySpan<byte> accountBytes,
        bool isCtx)
    {
        AchPaymentRecord payment = entry.Payment;
        record[0] = (byte)'6';
        WriteExactAscii(record.Slice(1, 2), payment.TransactionCode, "transactionCode");
        WriteExactAscii(record.Slice(3, 8), routingNumber[..8], "rdfiIdentification");
        record[11] = (byte)routingNumber[8];

        // Copy decrypted account bytes directly into the fixed-width record buffer without string allocation.
        accountBytes.CopyTo(record.Slice(12, 17));

        WriteExactAscii(record.Slice(29, 10), payment.AmountCents.ToString("D10", CultureInfo.InvariantCulture), "amountCents");
        WritePaddedAscii(record.Slice(39, 15), payment.IndividualIdentificationNumber, "individualIdentificationNumber");

        if (isCtx)
        {
            if (payment.IndividualName.Length > 16)
            {
                throw new BusinessRuleViolationException(
                    "Invalid CTX receiving company name.",
                    [
                        new BusinessRuleViolation(
                            "individualName",
                            "CTX_RECEIVING_COMPANY_NAME_TOO_LONG",
                            "CTX entries require individualName (receiving company name) to be 16 characters or fewer.")
                    ]);
            }

            WriteExactAscii(record.Slice(54, 4), payment.Addenda.Count.ToString("D4", CultureInfo.InvariantCulture), "addendaCount");
            WritePaddedAscii(record.Slice(58, 16), payment.IndividualName, "individualName");
            // Positions 74..75 remain reserved spaces.
        }
        else
        {
            WritePaddedAscii(record.Slice(54, 22), payment.IndividualName, "individualName");
        }

        WritePaddedAscii(record.Slice(76, 2), payment.DiscretionaryData, "discretionaryData");
        record[78] = payment.Addenda.Count > 0 ? (byte)'1' : (byte)'0';
        WriteExactAscii(record.Slice(79, 15), entry.TraceNumber, "traceNumber");
    }

    private static void WriteAddendaRecord(Span<byte> record, AchPaymentAddendaRecord addenda, string traceSuffix)
    {
        record[0] = (byte)'7';
        WriteExactAscii(record.Slice(1, 2), addenda.AddendaTypeCode, "addendaTypeCode");
        WritePaddedAscii(record.Slice(3, 80), addenda.PaymentRelatedInformation, "paymentRelatedInformation");
        WriteExactAscii(record.Slice(83, 4), addenda.SequenceNumber.ToString("D4", CultureInfo.InvariantCulture), "sequenceNumber");
        WriteExactAscii(record.Slice(87, 7), traceSuffix, "entryDetailSequenceNumber");
    }

    private static void WriteBatchControlRecord(
        Span<byte> record,
        NachaBatchGenerationInput batch,
        int batchEntryAddendaCount,
        string batchEntryHashText,
        long batchDebitCents,
        long batchCreditCents)
    {
        AchBatchHeaderTemplateRecord tpl = batch.BatchHeaderTemplate;
        record[0] = (byte)'8';
        WriteExactAscii(record.Slice(1, 3), tpl.ServiceClassCode, "serviceClassCode");
        WriteExactAscii(record.Slice(4, 6), batchEntryAddendaCount.ToString("D6", CultureInfo.InvariantCulture), "entryAddendaCount");
        WriteExactAscii(record.Slice(10, 10), batchEntryHashText, "entryHash");
        WriteExactAscii(record.Slice(20, 12), batchDebitCents.ToString("D12", CultureInfo.InvariantCulture), "totalDebitCents");
        WriteExactAscii(record.Slice(32, 12), batchCreditCents.ToString("D12", CultureInfo.InvariantCulture), "totalCreditCents");
        WritePaddedAscii(record.Slice(44, 10), tpl.CompanyIdentification, "companyIdentification");
        // Positions 54..78 remain spaces (MAC + Reserved).
        WriteExactAscii(record.Slice(79, 8), tpl.OriginatingDfiIdentification, "originatingDfiIdentification");
        WriteExactAscii(record.Slice(87, 7), batch.BatchNumber.ToString("D7", CultureInfo.InvariantCulture), "batchNumber");
    }

    private static void WriteFileControlRecord(
        Span<byte> record,
        int batchCount,
        int blockCount,
        int fileEntryAddendaCount,
        string fileEntryHashText,
        long fileTotalDebitCents,
        long fileTotalCreditCents)
    {
        record[0] = (byte)'9';
        WriteExactAscii(record.Slice(1, 6), batchCount.ToString("D6", CultureInfo.InvariantCulture), "batchCount");
        WriteExactAscii(record.Slice(7, 6), blockCount.ToString("D6", CultureInfo.InvariantCulture), "blockCount");
        WriteExactAscii(record.Slice(13, 8), fileEntryAddendaCount.ToString("D8", CultureInfo.InvariantCulture), "entryAddendaCount");
        WriteExactAscii(record.Slice(21, 10), fileEntryHashText, "entryHash");
        WriteExactAscii(record.Slice(31, 12), fileTotalDebitCents.ToString("D12", CultureInfo.InvariantCulture), "totalDebitCents");
        WriteExactAscii(record.Slice(43, 12), fileTotalCreditCents.ToString("D12", CultureInfo.InvariantCulture), "totalCreditCents");
        // Positions 55..93 remain spaces (Reserved).
    }

    private static void WriteExactAscii(Span<byte> destination, string value, string fieldName)
    {
        if (value.Length != destination.Length)
        {
            throw new InvalidOperationException($"NACHA field '{fieldName}' must be exactly {destination.Length} characters.");
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < 0x20 || c > 0x7E)
            {
                throw new InvalidOperationException($"NACHA field '{fieldName}' contains a non-printable ASCII character.");
            }

            destination[i] = (byte)c;
        }
    }

    private static void WritePaddedAscii(Span<byte> destination, string? value, string fieldName)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        if (value.Length > destination.Length)
        {
            throw new InvalidOperationException($"NACHA field '{fieldName}' exceeds maximum length {destination.Length}.");
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < 0x20 || c > 0x7E)
            {
                throw new InvalidOperationException($"NACHA field '{fieldName}' contains a non-printable ASCII character.");
            }

            destination[i] = (byte)c;
        }
    }

    private static void ValidateRoutingNumber(string routingNumber)
    {
        if (string.IsNullOrEmpty(routingNumber) || routingNumber.Length != 9 || !routingNumber.All(char.IsAsciiDigit))
        {
            throw new InvalidOperationException("Account token routing number must be exactly 9 ASCII digits.");
        }
    }

    private static void ValidateDecryptedAccountBytes(ReadOnlySpan<byte> accountBytes)
    {
        if (accountBytes.Length < AccountTokenLimits.MinAccountNumberLength
            || accountBytes.Length > AccountTokenLimits.MaxAccountNumberLength)
        {
            throw new InvalidOperationException("Decrypted account number length is outside the NACHA 1-17 character range.");
        }

        for (int i = 0; i < accountBytes.Length; i++)
        {
            byte b = accountBytes[i];
            if (b < 0x20 || b > 0x7E)
            {
                throw new InvalidOperationException("Decrypted account number contains a non-printable ASCII byte.");
            }
        }
    }

    private static void VerifyGeneratedBuffer(ReadOnlySpan<byte> buffer, int totalLines)
    {
        int expectedLength = (totalLines * RecordLength) + (totalLines - 1);
        if (buffer.Length != expectedLength)
        {
            throw new InvalidOperationException("Generated NACHA buffer length does not match expected blocked record size.");
        }

        for (int line = 0; line < totalLines; line++)
        {
            int offset = line * (RecordLength + 1);
            for (int col = 0; col < RecordLength; col++)
            {
                byte b = buffer[offset + col];
                if (b < 0x20 || b > 0x7E)
                {
                    throw new InvalidOperationException("Generated NACHA output contains a non-printable ASCII byte.");
                }
            }

            if (line < totalLines - 1 && buffer[offset + RecordLength] != LineFeedByte)
            {
                throw new InvalidOperationException("Generated NACHA record separator is invalid.");
            }
        }
    }
}

internal sealed record NachaFileGenerationRequest(
    AchFileHeaderTemplateRecord FileHeaderTemplate,
    DateOnly FileCreationDate,
    string FileCreationTime,
    string FileIdModifier,
    IReadOnlyList<NachaBatchGenerationInput> Batches,
    IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord> EncryptedTokens);

internal sealed record NachaBatchGenerationInput(
    Guid BatchId,
    int BatchNumber,
    AchBatchHeaderTemplateRecord BatchHeaderTemplate,
    DateOnly EffectiveEntryDate,
    IReadOnlyList<NachaEntryGenerationInput> Entries);

internal sealed record NachaEntryGenerationInput(
    AchPaymentRecord Payment,
    string TraceNumber);

internal sealed record NachaBatchControlSummary(
    Guid BatchId,
    int BatchNumber,
    int PaymentCount,
    int EntryAddendaCount,
    string EntryHash,
    long TotalDebitCents,
    long TotalCreditCents);

internal sealed record NachaGeneratedFileOutput(
    byte[] ContentBytes,
    int BatchCount,
    int BlockCount,
    int EntryAddendaCount,
    string EntryHash,
    long TotalDebitCents,
    long TotalCreditCents,
    int TotalLineCount,
    IReadOnlyList<NachaBatchControlSummary> BatchSummaries);
