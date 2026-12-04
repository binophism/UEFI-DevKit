using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Utilities;
using UefiDevExtension.Options;
using UefiDevExtension.Services;

namespace UefiDevExtension.Editor
{
    [Export(typeof(IAsyncQuickInfoSourceProvider))]
    [Name("UEFI Dev Kit Quick Info")]
    [ContentType("edk2-inf")]
    [ContentType("edk2-dec")]
    [ContentType("edk2-dsc")]
    [ContentType("edk2-fdf")]
    [ContentType("edk2-uni")]
    [ContentType("edk2-vfr")]
    [ContentType("uefi-asl")]
    [Order(Before = "Default Quick Info Presenter")]
    internal sealed class UefiQuickInfoSourceProvider : IAsyncQuickInfoSourceProvider
    {
        [Import]
        internal ITextDocumentFactoryService? DocumentFactoryService { get; set; }

        public IAsyncQuickInfoSource TryCreateQuickInfoSource(ITextBuffer textBuffer)
        {
            return textBuffer.Properties.GetOrCreateSingletonProperty(() =>
                new UefiQuickInfoSource(textBuffer, DocumentFactoryService));
        }
    }

    internal sealed class UefiQuickInfoSource : IAsyncQuickInfoSource
    {
        private static readonly Regex UuidRegex = new Regex(
            @"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b",
            RegexOptions.Compiled);

        private static readonly Regex CStructGuidRegex = new Regex(
            @"\{\s*0x[0-9a-fA-F]{1,8}\s*,\s*0x[0-9a-fA-F]{1,4}\s*,\s*0x[0-9a-fA-F]{1,4}\s*,\s*\{\s*0x[0-9a-fA-F]{1,2}(?:\s*,\s*0x[0-9a-fA-F]{1,2}){7}\s*\}\s*\}",
            RegexOptions.Compiled);

        private static readonly Regex SectionRegex = new Regex(@"^\s*(\[[^\]\r\n]+\])", RegexOptions.Compiled);

        private readonly ITextBuffer _buffer;
        private readonly ITextDocumentFactoryService? _docFactory;

        public UefiQuickInfoSource(ITextBuffer buffer, ITextDocumentFactoryService? docFactory)
        {
            _buffer = buffer;
            _docFactory = docFactory;
        }

        public async Task<QuickInfoItem?> GetQuickInfoItemAsync(IAsyncQuickInfoSession session, CancellationToken cancellationToken)
        {
            SnapshotPoint? triggerPoint = session.GetTriggerPoint(_buffer.CurrentSnapshot);
            if (!triggerPoint.HasValue)
                return null;

            ITextSnapshot snapshot = triggerPoint.Value.Snapshot;
            ITextSnapshotLine line = triggerPoint.Value.GetContainingLine();
            string lineText = line.GetText();
            int column = triggerPoint.Value.Position - line.Start.Position;

            // 1. GUID inspection (UUID or C struct)
            foreach (Match m in UuidRegex.Matches(lineText))
            {
                if (column >= m.Index && column <= m.Index + m.Length && GuidHelper.TryParseGuid(m.Value, out Guid g))
                {
                    ITrackingSpan span = snapshot.CreateTrackingSpan(line.Start.Position + m.Index, m.Length, SpanTrackingMode.EdgeInclusive);
                    return new QuickInfoItem(span, BuildGuidCard(g));
                }
            }

            foreach (Match m in CStructGuidRegex.Matches(lineText))
            {
                if (column >= m.Index && column <= m.Index + m.Length && GuidHelper.TryParseGuid(m.Value, out Guid g))
                {
                    ITrackingSpan span = snapshot.CreateTrackingSpan(line.Start.Position + m.Index, m.Length, SpanTrackingMode.EdgeInclusive);
                    return new QuickInfoItem(span, BuildGuidCard(g));
                }
            }

            // 2. EDK II Section header
            Match secMatch = SectionRegex.Match(lineText);
            if (secMatch.Success)
            {
                Group g = secMatch.Groups[1];
                if (column >= g.Index && column <= g.Index + g.Length &&
                    Edk2CatalogDocs.TryGetSectionDoc(g.Value, out string title, out string desc))
                {
                    ITrackingSpan span = snapshot.CreateTrackingSpan(line.Start.Position + g.Index, g.Length, SpanTrackingMode.EdgeInclusive);
                    return new QuickInfoItem(span, BuildDocCard(title, desc));
                }
            }

            // 3. Referenced file path resolution
            string? extractedPath = Edk2WorkspaceParser.ExtractPathFromLine(lineText, column);
            if (!string.IsNullOrWhiteSpace(extractedPath))
            {
                int idx = lineText.IndexOf(extractedPath!, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0 && column >= idx && column <= idx + extractedPath!.Length)
                {
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
                    var options = UefiOptionsPage.Instance;
                    string workspace = UefiBuildService.ResolveWorkspace(options);
                    string packagesPath = options.PackagesPath;

                    string? currentDir = null;
                    if (_docFactory != null && _docFactory.TryGetTextDocument(_buffer, out ITextDocument doc) && !string.IsNullOrEmpty(doc.FilePath))
                    {
                        currentDir = Path.GetDirectoryName(doc.FilePath);
                    }

                    string? resolved = Edk2WorkspaceParser.ResolveEdk2Path(extractedPath, workspace, packagesPath, currentDir);
                    ITrackingSpan span = snapshot.CreateTrackingSpan(line.Start.Position + idx, extractedPath.Length, SpanTrackingMode.EdgeInclusive);
                    return new QuickInfoItem(span, BuildPathCard(extractedPath, resolved));
                }
            }

            // 4. Keyword documentation
            if (TryGetWordAt(lineText, column, out int wordStart, out string word) &&
                Edk2CatalogDocs.TryGetKeywordDoc(word, out string kwTitle, out string kwDesc))
            {
                ITrackingSpan span = snapshot.CreateTrackingSpan(line.Start.Position + wordStart, word.Length, SpanTrackingMode.EdgeInclusive);
                return new QuickInfoItem(span, BuildDocCard(kwTitle, kwDesc));
            }

            return null;
        }

        private static ContainerElement BuildGuidCard(Guid guid)
        {
            return new ContainerElement(
                ContainerElementStyle.Stacked,
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Keyword, "EFI GUID Inspector")),
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Comment, "UUID: "),
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.String, GuidHelper.FormatRegistry(guid))),
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Comment, "C:    "),
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Identifier, GuidHelper.FormatCStruct(guid))));
        }

        private static ContainerElement BuildDocCard(string title, string description)
        {
            return new ContainerElement(
                ContainerElementStyle.Stacked,
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Keyword, title)),
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Text, description)));
        }

        private static ContainerElement BuildPathCard(string rawPath, string? resolvedPath)
        {
            bool exists = resolvedPath != null && (File.Exists(resolvedPath) || Directory.Exists(resolvedPath));
            return new ContainerElement(
                ContainerElementStyle.Stacked,
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Keyword, "EDK II Path Reference"),
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Comment, exists ? "  (Found)" : "  (Not found)")),
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.String, resolvedPath ?? rawPath)),
                new ClassifiedTextElement(
                    new ClassifiedTextRun(PredefinedClassificationTypeNames.Comment, "Use Ctrl+Alt+O or context menu 'Open Referenced EDK II File' to open.")));
        }

        private static bool TryGetWordAt(string text, int column, out int start, out string word)
        {
            start = 0;
            word = string.Empty;
            if (string.IsNullOrEmpty(text) || column < 0 || column > text.Length)
                return false;

            int pos = Math.Min(column, text.Length - 1);
            if (!IsWordChar(text[pos]) && pos > 0 && IsWordChar(text[pos - 1]))
                pos--;

            if (!IsWordChar(text[pos]))
                return false;

            start = pos;
            while (start > 0 && IsWordChar(text[start - 1]))
                start--;

            int end = pos;
            while (end + 1 < text.Length && IsWordChar(text[end + 1]))
                end++;

            word = text.Substring(start, end - start + 1);
            return word.Length > 0;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        public void Dispose()
        {
        }
    }
}
