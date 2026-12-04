using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;
using UefiDevExtension.Classifier;

namespace UefiDevExtension.Editor
{
    public readonly struct OutliningRegionSpec
    {
        public OutliningRegionSpec(int startLine, int startColumn, int endLine, int endColumn, string collapsedText)
        {
            StartLine = startLine;
            StartColumn = startColumn;
            EndLine = endLine;
            EndColumn = endColumn;
            CollapsedText = collapsedText;
        }

        public int StartLine { get; }
        public int StartColumn { get; }
        public int EndLine { get; }
        public int EndColumn { get; }
        public string CollapsedText { get; }
    }

    public static class UefiOutliningEngine
    {
        private static readonly Regex SectionHeaderRegex = new Regex(@"^\s*(?<header>\[[^\]\r\n]+\])", RegexOptions.Compiled);

        public static IReadOnlyList<OutliningRegionSpec> FindRegions(IReadOnlyList<string> lines, string contentTypeName)
        {
            var regions = new List<OutliningRegionSpec>();
            if (lines.Count < 2)
                return regions;

            if (UefiClassifierEngine.IsIniFamily(contentTypeName))
            {
                FindIniSections(lines, regions);
                FindBraceBlocks(lines, regions, supportsHashComments: true);
            }
            else if (string.Equals(contentTypeName, "uefi-asl", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(contentTypeName, "edk2-vfr", StringComparison.OrdinalIgnoreCase))
            {
                FindBraceBlocks(lines, regions, supportsHashComments: false);
            }

            return regions;
        }

        private static void FindIniSections(IReadOnlyList<string> lines, List<OutliningRegionSpec> regions)
        {
            int activeStartLine = -1;
            int activeStartCol = 0;
            string activeLabel = string.Empty;

            for (int i = 0; i < lines.Count; i++)
            {
                Match m = SectionHeaderRegex.Match(lines[i]);
                if (m.Success)
                {
                    CloseIniSection(lines, regions, activeStartLine, activeStartCol, i - 1, activeLabel);
                    Group g = m.Groups["header"];
                    activeStartLine = i;
                    activeStartCol = g.Index + g.Length;
                    activeLabel = g.Value;
                }
            }

            CloseIniSection(lines, regions, activeStartLine, activeStartCol, lines.Count - 1, activeLabel);
        }

        private static void CloseIniSection(
            IReadOnlyList<string> lines,
            List<OutliningRegionSpec> regions,
            int startLine,
            int startCol,
            int candidateEndLine,
            string label)
        {
            if (startLine < 0)
                return;

            int endLine = candidateEndLine;
            while (endLine > startLine && string.IsNullOrWhiteSpace(lines[endLine]))
                endLine--;

            if (endLine > startLine)
            {
                int bodyLines = endLine - startLine;
                regions.Add(new OutliningRegionSpec(
                    startLine,
                    startCol,
                    endLine,
                    lines[endLine].Length,
                    $" ... ({bodyLines} line{(bodyLines == 1 ? string.Empty : "s")})"));
            }
        }

        private static void FindBraceBlocks(IReadOnlyList<string> lines, List<OutliningRegionSpec> regions, bool supportsHashComments)
        {
            var stack = new Stack<(int Line, int Col)>();
            bool inBlockComment = false;

            for (int lineIdx = 0; lineIdx < lines.Count; lineIdx++)
            {
                string text = lines[lineIdx];
                bool inString = false;

                for (int col = 0; col < text.Length; col++)
                {
                    if (inBlockComment)
                    {
                        if (text[col] == '*' && col + 1 < text.Length && text[col + 1] == '/')
                        {
                            inBlockComment = false;
                            col++;
                        }
                        continue;
                    }

                    char ch = text[col];
                    if (inString)
                    {
                        if (ch == '\\' && col + 1 < text.Length)
                        {
                            col++;
                            continue;
                        }
                        if (ch == '"')
                            inString = false;
                        continue;
                    }

                    if (ch == '"')
                    {
                        inString = true;
                    }
                    else if (ch == '/' && col + 1 < text.Length)
                    {
                        if (text[col + 1] == '/')
                            break;
                        if (!supportsHashComments && text[col + 1] == '*')
                        {
                            inBlockComment = true;
                            col++;
                        }
                    }
                    else if (supportsHashComments && ch == '#')
                    {
                        break;
                    }
                    else if (ch == '{')
                    {
                        stack.Push((lineIdx, col));
                    }
                    else if (ch == '}' && stack.Count > 0)
                    {
                        var open = stack.Pop();
                        if (lineIdx > open.Line)
                        {
                            // Skip single-line C struct GUIDs; fold multi-line blocks
                            regions.Add(new OutliningRegionSpec(
                                open.Line,
                                open.Col,
                                lineIdx,
                                col + 1,
                                "{ ... }"));
                        }
                    }
                }
            }
        }
    }

    [Export(typeof(ITaggerProvider))]
    [TagType(typeof(IOutliningRegionTag))]
    [ContentType("edk2-inf")]
    [ContentType("edk2-dec")]
    [ContentType("edk2-dsc")]
    [ContentType("edk2-fdf")]
    [ContentType("edk2-vfr")]
    [ContentType("uefi-asl")]
    public sealed class UefiOutliningTaggerProvider : ITaggerProvider
    {
        public ITagger<T>? CreateTagger<T>(ITextBuffer buffer) where T : ITag
        {
            return buffer.Properties.GetOrCreateSingletonProperty(() => new UefiOutliningTagger(buffer)) as ITagger<T>;
        }
    }

    internal sealed class UefiOutliningTagger : ITagger<IOutliningRegionTag>
    {
        private readonly ITextBuffer _buffer;
        private readonly string _contentTypeName;
        private readonly object _lock = new object();
        private ITextSnapshot? _cachedSnapshot;
        private IReadOnlyList<OutliningRegionSpec> _cachedRegions = Array.Empty<OutliningRegionSpec>();

        public UefiOutliningTagger(ITextBuffer buffer)
        {
            _buffer = buffer;
            _contentTypeName = buffer.ContentType.TypeName;
            _buffer.Changed += OnBufferChanged;
        }

        public event EventHandler<SnapshotSpanEventArgs>? TagsChanged;

        private void OnBufferChanged(object sender, TextContentChangedEventArgs e)
        {
            if (e.After != null)
            {
                TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(e.After, 0, e.After.Length)));
            }
        }

        public IEnumerable<ITagSpan<IOutliningRegionTag>> GetTags(NormalizedSnapshotSpanCollection spans)
        {
            if (spans.Count == 0)
                yield break;

            ITextSnapshot snapshot = spans[0].Snapshot;
            IReadOnlyList<OutliningRegionSpec> regions = GetOrComputeRegions(snapshot);
            if (regions.Count == 0)
                yield break;

            SnapshotSpan fullRequest = new SnapshotSpan(spans[0].Start, spans[spans.Count - 1].End);

            foreach (OutliningRegionSpec spec in regions)
            {
                if (spec.StartLine >= snapshot.LineCount || spec.EndLine >= snapshot.LineCount)
                    continue;

                ITextSnapshotLine startLine = snapshot.GetLineFromLineNumber(spec.StartLine);
                ITextSnapshotLine endLine = snapshot.GetLineFromLineNumber(spec.EndLine);

                int startPos = Math.Min(startLine.End.Position, startLine.Start.Position + spec.StartColumn);
                int endPos = Math.Min(endLine.End.Position, endLine.Start.Position + spec.EndColumn);
                if (endPos <= startPos)
                    continue;

                var regionSpan = new SnapshotSpan(snapshot, startPos, endPos - startPos);
                if (!fullRequest.IntersectsWith(regionSpan))
                    continue;

                string hoverPreview = regionSpan.GetText();
                if (hoverPreview.Length > 1200)
                    hoverPreview = hoverPreview.Substring(0, 1200) + "\n...";

                yield return new TagSpan<IOutliningRegionTag>(
                    regionSpan,
                    new OutliningRegionTag(false, false, spec.CollapsedText, hoverPreview));
            }
        }

        private IReadOnlyList<OutliningRegionSpec> GetOrComputeRegions(ITextSnapshot snapshot)
        {
            lock (_lock)
            {
                if (ReferenceEquals(_cachedSnapshot, snapshot))
                    return _cachedRegions;

                var lines = new string[snapshot.LineCount];
                for (int i = 0; i < snapshot.LineCount; i++)
                {
                    lines[i] = snapshot.GetLineFromLineNumber(i).GetText();
                }

                _cachedRegions = UefiOutliningEngine.FindRegions(lines, _contentTypeName);
                _cachedSnapshot = snapshot;
                return _cachedRegions;
            }
        }
    }
}
