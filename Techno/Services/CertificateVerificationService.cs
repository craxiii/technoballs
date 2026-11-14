using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Techno.Models;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Techno.Services
{
    public class CertificateVerificationResult
    {
        public string ExtractedName { get; set; } = "—";
        public string ExtractedCertId { get; set; } = "—";
        public string ExtractedSerial { get; set; } = "—";
        public DateTime? ExtractedCompletionDate { get; set; }
        public DateTime? CalculatedValidUntil { get; set; }

        public string CheckNameStatus { get; set; } = "✕ Could not read";
        public string CheckCertIdStatus { get; set; } = "✕ Could not read";
        public string CheckSerialStatus { get; set; } = "✕ Could not read";
        public string CheckCompletionStatus { get; set; } = "✕ Could not read";
        public string CheckValidUntilStatus { get; set; } = "✕ Could not calculate";

        public string VerificationBadge { get; set; } = "COULD NOT READ";
        public string VerificationSummary { get; set; } = "Could not extract certificate fields from the uploaded PDF.";
        public int PassedCount { get; set; }
    }

    public class CertificateVerificationService
    {
        private static readonly HashSet<string> SignatureAndHeaderNoise = new(StringComparer.OrdinalIgnoreCase)
        {
            "CERTIFLIGHT",
            "CERTIFICATE",
            "OF COMPLETION",
            "CERTIFICATE OF COMPLETION",
            "THIS CERTIFIES THAT",
            "QUALITY MANAGER",
            "ACCOUNTABLE MANAGER",
            "CRAXI CONCEPCION",
            "JOSHUA INGENTE"
        };

        public async Task<CertificateVerificationResult> VerifyCertificateAsync(
            byte[] fileBytes,
            string fileName,
            UserProfile mechanic,
            QualificationCatalogItem selectedCourse,
            IEnumerable<QualificationCatalogItem> allCatalogCourses,
            int expectedNextSerial)
        {
            var result = new CertificateVerificationResult();
            string ext = Path.GetExtension(fileName).ToLowerInvariant();

            if (ext != ".pdf")
            {
                result.VerificationBadge = "INVALID FORMAT";
                result.VerificationSummary = "Only standardized PDF certificates are accepted.";
                return result;
            }

            List<string> lines = await ExtractLinesViaWindowsOcrAsync(fileBytes);
            string fullText = string.Join("\n", lines);

            if (lines.Count == 0 || string.IsNullOrWhiteSpace(fullText))
            {
                result.VerificationBadge = "COULD NOT READ";
                result.VerificationSummary = "Windows OCR could not detect any text on the uploaded PDF.";
                return result;
            }

            var knownCodes = allCatalogCourses
                .Select(c => NormalizeCodeToUnderscore(c.Code))
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var (parsedCertId, parsedSerial) = ExtractCertIdAndSerial(fullText, lines, knownCodes);
            string? parsedDateStr = ExtractCompletionDateString(fullText);
            string? parsedName = ExtractRecipientName(lines, mechanic.Name, knownCodes);

            int readableFields = new[] { parsedName, parsedCertId, parsedSerial, parsedDateStr }
                .Count(v => !string.IsNullOrWhiteSpace(v));

            if (readableFields < 2)
            {
                result.VerificationBadge = "COULD NOT READ";
                result.VerificationSummary = "Fewer than 2 certificate fields could be read from the uploaded PDF.";
                return result;
            }

            int passed = 0;

            // 1. Name Check
            result.ExtractedName = string.IsNullOrWhiteSpace(parsedName) ? "Not found" : parsedName;
            if (!string.IsNullOrWhiteSpace(parsedName) && NamesMatch(parsedName, mechanic.Name))
            {
                result.CheckNameStatus = "✓ Matches";
                passed++;
            }
            else
            {
                result.CheckNameStatus = string.IsNullOrWhiteSpace(parsedName)
                    ? "⚠ Not found"
                    : $"⚠ Mismatch ({parsedName})";
            }

            // 2. Certificate ID Check (comprehends hyphens '-' on PDF as underscores '_' for DB)
            string expectedCode = NormalizeCodeToUnderscore(selectedCourse.Code);
            string normalizedExtractedCode = string.IsNullOrWhiteSpace(parsedCertId)
                ? string.Empty
                : NormalizeCodeToUnderscore(parsedCertId);

            result.ExtractedCertId = string.IsNullOrWhiteSpace(normalizedExtractedCode) ? "Not found" : normalizedExtractedCode;
            if (!string.IsNullOrWhiteSpace(normalizedExtractedCode) &&
                normalizedExtractedCode.Equals(expectedCode, StringComparison.OrdinalIgnoreCase))
            {
                result.CheckCertIdStatus = "✓ Matches";
                passed++;
            }
            else
            {
                result.CheckCertIdStatus = string.IsNullOrWhiteSpace(normalizedExtractedCode)
                    ? $"⚠ Expected {expectedCode}"
                    : $"⚠ Found {normalizedExtractedCode} (expected {expectedCode})";
            }

            // 3. Progressive Serial Number Check (001 -> 002 -> 003 per certificate type)
            string expectedFormatted = expectedNextSerial.ToString("D3");
            result.ExtractedSerial = string.IsNullOrWhiteSpace(parsedSerial) ? "Not found" : parsedSerial;

            if (!string.IsNullOrWhiteSpace(parsedSerial) && int.TryParse(parsedSerial, out int parsedSerialNum))
            {
                if (parsedSerialNum == expectedNextSerial)
                {
                    result.CheckSerialStatus = $"✓ Valid next ({expectedFormatted})";
                    passed++;
                }
                else if (parsedSerialNum < expectedNextSerial)
                {
                    result.CheckSerialStatus = $"✕ Duplicate/used (expected {expectedFormatted})";
                }
                else
                {
                    result.CheckSerialStatus = $"⚠ Out of order (expected {expectedFormatted})";
                }
            }
            else
            {
                result.CheckSerialStatus = $"⚠ Missing (expected {expectedFormatted})";
            }

            // 4. Completion Date Check
            if (!string.IsNullOrWhiteSpace(parsedDateStr) && TryParseCertDate(parsedDateStr, out DateTime compDate))
            {
                result.ExtractedCompletionDate = compDate.Date;
                if (compDate.Date <= DateTime.Today.AddDays(1))
                {
                    result.CheckCompletionStatus = $"✓ {compDate:dd MMM yyyy}";
                    passed++;

                    // 5. Valid Until Calculation (Completion Date + catalog expiration_days)
                    int expDays = selectedCourse.ExpirationDays > 0 ? selectedCourse.ExpirationDays : 730;
                    result.CalculatedValidUntil = compDate.Date.AddDays(expDays);
                    result.CheckValidUntilStatus = $"✓ {result.CalculatedValidUntil:dd MMM yyyy}";
                    passed++;
                }
                else
                {
                    result.CheckCompletionStatus = "⚠ Future date";
                    result.CheckValidUntilStatus = "⚠ Pending valid date";
                }
            }
            else
            {
                result.CheckCompletionStatus = "⚠ Could not read date";
                result.CheckValidUntilStatus = "⚠ Pending valid date";
            }

            result.PassedCount = passed;

            if (passed == 5)
            {
                result.VerificationBadge = "ALL CHECKS PASSED";
                result.VerificationSummary = $"Read {result.ExtractedName} • {result.ExtractedCertId} #{result.ExtractedSerial}. Ready to approve.";
            }
            else
            {
                int failedCount = 5 - passed;
                result.VerificationBadge = $"{failedCount} FIELD CHECK{(failedCount == 1 ? "" : "S")} NEEDED";
                result.VerificationSummary = $"{passed} of 5 checks passed (Read: {result.ExtractedName}, {result.ExtractedCertId} #{result.ExtractedSerial}).";
            }

            return result;
        }

        private static string NormalizeCodeToUnderscore(string rawCode) =>
            Regex.Replace(rawCode.Trim(), @"[-–—_]+", "_").ToUpperInvariant();

        private static async Task<List<string>> ExtractLinesViaWindowsOcrAsync(byte[] pdfBytes)
        {
            var extractedLines = new List<string>();

            try
            {
                using var pdfStream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(pdfStream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(pdfBytes);
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                    writer.DetachStream();
                }

                pdfStream.Seek(0);
                PdfDocument pdfDoc = await PdfDocument.LoadFromStreamAsync(pdfStream);
                if (pdfDoc.PageCount == 0) return extractedLines;

                OcrEngine? ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages()
                                       ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"));

                if (ocrEngine == null) return extractedLines;

                using PdfPage page = pdfDoc.GetPage(0);
                using var imageStream = new InMemoryRandomAccessStream();

                var renderOptions = new PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Max(2600, page.Size.Width * 3.0)
                };

                await page.RenderToStreamAsync(imageStream, renderOptions);
                imageStream.Seek(0);

                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(imageStream);
                using SoftwareBitmap softwareBitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied);

                OcrResult ocrResult = await ocrEngine.RecognizeAsync(softwareBitmap);
                foreach (OcrLine line in ocrResult.Lines)
                {
                    string clean = Regex.Replace(line.Text, @"\s+", " ").Trim();
                    if (!string.IsNullOrWhiteSpace(clean))
                    {
                        extractedLines.Add(clean);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Windows OCR Error]: {ex.Message}");
            }

            return extractedLines;
        }

        private static string BuildOcrFlexibleCodePattern(string underscoredCode)
        {
            // Matches hyphenated ("L2-LINE-MAINT"), underscored ("L2_LINE_MAINT"), or spaced forms
            var parts = underscoredCode.Split('_', StringSplitOptions.RemoveEmptyEntries);
            var regexParts = parts.Select(part =>
            {
                var chars = part.Select(ch => ch switch
                {
                    'I' or 'i' or 'L' or 'l' => "[IilL1]",
                    'O' or 'o' => "[Oo0]",
                    _ => Regex.Escape(ch.ToString())
                });
                return string.Concat(chars);
            });

            return string.Join(@"[-–—_.,\s]*", regexParts);
        }

        private static string NormalizeOcrSkeleton(string text)
        {
            string upper = Regex.Replace(text.ToUpperInvariant(), @"[^A-Z0-9]", "");
            upper = Regex.Replace(upper, @"(?<=[A-Z])1(?=[A-Z])", "I");
            return upper;
        }

        private static (string? CertId, string? Serial) ExtractCertIdAndSerial(
            string fullText,
            List<string> lines,
            HashSet<string> knownCodes)
        {
            string normalizedFull = Regex.Replace(fullText, @"\s+", " ");

            // 1. Match known catalog code (e.g., PDF "L2-LINE-MAINT 001" -> DB "L2_LINE_MAINT" + "001")
            foreach (string code in knownCodes.OrderByDescending(c => c.Length))
            {
                string flexCode = BuildOcrFlexibleCodePattern(code);
                var match = Regex.Match(
                    normalizedFull,
                    $@"\b({flexCode})\s*[-–.,]?\s*(\d{{3,}})\b",
                    RegexOptions.IgnoreCase);

                if (match.Success)
                {
                    return (NormalizeCodeToUnderscore(code), match.Groups[2].Value);
                }
            }

            // 2. Match any hyphenated or underscored certificate code + digits (e.g., "L3-LINE-MAINT 001")
            var genericMatch = Regex.Match(
                normalizedFull,
                @"\b([A-Z0-9]+(?:[-–—_][A-Z0-9]+)+)\s+(\d{3,})\b",
                RegexOptions.IgnoreCase);

            if (genericMatch.Success)
            {
                return (NormalizeCodeToUnderscore(genericMatch.Groups[1].Value), genericMatch.Groups[2].Value);
            }

            // 3. Fallback when OCR splits Cert ID and Serial onto separate lines
            string? foundCode = knownCodes
                .OrderByDescending(c => c.Length)
                .FirstOrDefault(c =>
                {
                    string flexCode = BuildOcrFlexibleCodePattern(c);
                    return Regex.IsMatch(normalizedFull, $@"\b{flexCode}\b", RegexOptions.IgnoreCase);
                });

            string? foundSerial = null;
            for (int i = 0; i < lines.Count; i++)
            {
                if (Regex.IsMatch(lines[i], @"^\d{3,6}$"))
                {
                    foundSerial = lines[i];

                    if (foundCode == null && i > 0)
                    {
                        string prevSkeleton = NormalizeOcrSkeleton(lines[i - 1]);
                        foundCode = knownCodes
                            .OrderByDescending(c => c.Length)
                            .FirstOrDefault(c => prevSkeleton.Contains(NormalizeOcrSkeleton(c), StringComparison.Ordinal));
                    }
                    break;
                }
            }

            // 4. Whole-text skeleton fallback
            if (foundCode == null)
            {
                string fullSkeleton = NormalizeOcrSkeleton(normalizedFull);
                foundCode = knownCodes
                    .OrderByDescending(c => c.Length)
                    .FirstOrDefault(c => fullSkeleton.Contains(NormalizeOcrSkeleton(c), StringComparison.Ordinal));
            }

            return (foundCode != null ? NormalizeCodeToUnderscore(foundCode) : null, foundSerial);
        }

        private static string? ExtractCompletionDateString(string fullText)
        {
            string normalized = Regex.Replace(fullText, @"\s+", " ");
            const string monthNames = "January|February|March|April|May|June|July|August|September|October|November|December|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sep|Oct|Nov|Dec";

            var longDate = Regex.Match(normalized, $@"\b(?:{monthNames})\s+\d{{1,2}},?\s+\d{{4}}\b", RegexOptions.IgnoreCase);
            if (longDate.Success) return longDate.Value.Trim();

            var dayFirstDate = Regex.Match(normalized, $@"\b\d{{1,2}}\s+(?:{monthNames})\s+\d{{4}}\b", RegexOptions.IgnoreCase);
            if (dayFirstDate.Success) return dayFirstDate.Value.Trim();

            var isoDate = Regex.Match(normalized, @"\b\d{4}-\d{2}-\d{2}\b");
            if (isoDate.Success) return isoDate.Value.Trim();

            return null;
        }

        private static string? ExtractRecipientName(
            List<string> lines,
            string expectedMechanicName,
            HashSet<string> knownCodes)
        {
            foreach (string line in lines)
            {
                if (!IsStructuralHeaderLine(line, knownCodes) && NamesMatch(line, expectedMechanicName))
                {
                    return line;
                }
            }

            for (int i = 0; i < lines.Count - 1; i++)
            {
                if (lines[i].Contains("THIS CERTIFIES THAT", StringComparison.OrdinalIgnoreCase))
                {
                    string candidate = lines[i + 1];
                    if (!IsStructuralHeaderLine(candidate, knownCodes))
                    {
                        return candidate;
                    }
                }
            }

            foreach (string line in lines)
            {
                if (IsStructuralHeaderLine(line, knownCodes) || SignatureAndHeaderNoise.Contains(line))
                    continue;

                if (Regex.IsMatch(line, @"^[A-Za-zÀ-ÿ]+(?:\s+[A-Za-zÀ-ÿ]\.?)?(?:\s+[A-Za-zÀ-ÿ]+){1,3}$"))
                {
                    return line;
                }
            }

            return null;
        }

        private static bool IsStructuralHeaderLine(string line, HashSet<string> knownCodes)
        {
            if (line.Length > 45 || line.Any(char.IsDigit)) return true;
            if (line.Contains("CERTIFLIGHT", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("CERTIFICATE", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("OF COMPLETION", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("THIS CERTIFIES", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("MANAGER", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("successfully completed", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (string code in knownCodes)
            {
                string flexCode = BuildOcrFlexibleCodePattern(code);
                if (Regex.IsMatch(line, flexCode, RegexOptions.IgnoreCase)) return true;
            }

            return false;
        }

        private static bool NamesMatch(string certName, string dbName)
        {
            static string Normalize(string input)
            {
                var tokens = Regex.Replace(input.ToLowerInvariant(), @"[^a-z\s]", " ")
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(t => t.Length > 1);
                return string.Join(" ", tokens);
            }

            string a = Normalize(certName);
            string b = Normalize(dbName);
            return !string.IsNullOrEmpty(a) && (a == b || a.Contains(b) || b.Contains(a));
        }

        private static bool TryParseCertDate(string raw, out DateTime date)
        {
            string cleaned = raw.Trim();
            string[] formats =
            {
                "MMMM d, yyyy", "MMMM dd, yyyy", "MMMM d yyyy", "MMMM dd yyyy",
                "MMM d, yyyy", "MMM dd, yyyy", "dd MMM yyyy", "d MMM yyyy",
                "dd MMMM yyyy", "d MMMM yyyy", "yyyy-MM-dd", "MM/dd/yyyy", "dd/MM/yyyy"
            };

            return DateTime.TryParseExact(cleaned, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date)
                || DateTime.TryParse(cleaned, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date);
        }
    }
}