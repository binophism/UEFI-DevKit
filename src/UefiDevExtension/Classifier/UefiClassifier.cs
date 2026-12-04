using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;

namespace UefiDevExtension.Classifier
{
    public class UefiClassifier : IClassifier
    {
        private readonly string _contentTypeName;
        private readonly IClassificationType _commentType;
        private readonly IClassificationType _keywordType;
        private readonly IClassificationType _preprocessorType;
        private readonly IClassificationType _stringType;
        private readonly IClassificationType _numberType;
        private readonly IClassificationType _sectionType;
        private readonly IClassificationType _guidType;
        private readonly IClassificationType _macroType;
        private readonly IClassificationType _pcdType;
        private readonly IClassificationType _directiveType;

        private readonly object _cacheLock = new object();
        private int _cachedVersion = -1;
        private bool[] _lineStartsInBlockComment = Array.Empty<bool>();

        public UefiClassifier(IClassificationTypeRegistryService registry, string contentTypeName, ITextBuffer? textBuffer = null)
        {
            _contentTypeName = contentTypeName;

            _commentType = registry.GetClassificationType(PredefinedClassificationTypeNames.Comment);
            _keywordType = registry.GetClassificationType(PredefinedClassificationTypeNames.Keyword);
            _preprocessorType = registry.GetClassificationType(PredefinedClassificationTypeNames.PreprocessorKeyword);
            _stringType = registry.GetClassificationType(PredefinedClassificationTypeNames.String);
            _numberType = registry.GetClassificationType(PredefinedClassificationTypeNames.Number);
            _sectionType = registry.GetClassificationType(UefiClassificationDefinitions.SectionHeaderClassification);
            _guidType = registry.GetClassificationType(UefiClassificationDefinitions.GuidClassification);
            _macroType = registry.GetClassificationType(UefiClassificationDefinitions.MacroClassification);
            _pcdType = registry.GetClassificationType(UefiClassificationDefinitions.PcdClassification);
            _directiveType = registry.GetClassificationType(UefiClassificationDefinitions.DirectiveClassification);

            if (textBuffer != null && UefiClassifierEngine.SupportsBlockComments(contentTypeName))
            {
                textBuffer.Changed += OnTextBufferChanged;
            }
        }

        public event EventHandler<ClassificationChangedEventArgs>? ClassificationChanged;

        private void OnTextBufferChanged(object sender, TextContentChangedEventArgs e)
        {
            if (e.Changes.Count == 0 || ClassificationChanged == null)
                return;

            foreach (ITextChange change in e.Changes)
            {
                if (change.OldText.IndexOf('/') >= 0 || change.OldText.IndexOf('*') >= 0 ||
                    change.NewText.IndexOf('/') >= 0 || change.NewText.IndexOf('*') >= 0)
                {
                    int startLineOffset = e.After.GetLineFromPosition(change.NewPosition).Start.Position;
                    ClassificationChanged?.Invoke(
                        this,
                        new ClassificationChangedEventArgs(new SnapshotSpan(e.After, startLineOffset, e.After.Length - startLineOffset)));
                    return;
                }
            }
        }

        public IList<ClassificationSpan> GetClassificationSpans(SnapshotSpan span)
        {
            var classifications = new List<ClassificationSpan>();
            ITextSnapshot snapshot = span.Snapshot;
            if (snapshot.Length == 0 || span.Length == 0)
                return classifications;

            bool supportsBlock = UefiClassifierEngine.SupportsBlockComments(_contentTypeName);
            bool[]? startStates = supportsBlock ? GetBlockCommentStates(snapshot) : null;

            int startLine = span.Start.GetContainingLine().LineNumber;
            int endLine = span.End.GetContainingLine().LineNumber;

            for (int lineNum = startLine; lineNum <= endLine; lineNum++)
            {
                ITextSnapshotLine line = snapshot.GetLineFromLineNumber(lineNum);
                string text = line.GetText();
                if (string.IsNullOrEmpty(text))
                    continue;

                bool inBlock = startStates != null && lineNum < startStates.Length && startStates[lineNum];
                int lineOffset = line.Start.Position;

                IReadOnlyList<UefiToken> tokens = UefiClassifierEngine.TokenizeLine(text, _contentTypeName, ref inBlock);
                foreach (UefiToken token in tokens)
                {
                    IClassificationType type = MapTokenType(token.Kind);
                    classifications.Add(new ClassificationSpan(
                        new SnapshotSpan(snapshot, lineOffset + token.Start, token.Length),
                        type));
                }
            }

            return classifications;
        }

        private bool[] GetBlockCommentStates(ITextSnapshot snapshot)
        {
            int version = snapshot.Version.VersionNumber;
            lock (_cacheLock)
            {
                if (_cachedVersion == version && _lineStartsInBlockComment.Length == snapshot.LineCount)
                    return _lineStartsInBlockComment;

                int count = snapshot.LineCount;
                var states = new bool[count];
                bool inBlock = false;

                for (int i = 0; i < count; i++)
                {
                    states[i] = inBlock;
                    string text = snapshot.GetLineFromLineNumber(i).GetText();
                    inBlock = AdvanceBlockCommentState(text, inBlock);
                }

                _lineStartsInBlockComment = states;
                _cachedVersion = version;
                return states;
            }
        }

        private static bool AdvanceBlockCommentState(string text, bool inBlock)
        {
            int len = text.Length;
            int pos = 0;
            bool inString = false;

            while (pos < len)
            {
                if (inBlock)
                {
                    int close = text.IndexOf("*/", pos, StringComparison.Ordinal);
                    if (close < 0)
                        return true;
                    inBlock = false;
                    pos = close + 2;
                    continue;
                }

                char ch = text[pos];
                if (inString)
                {
                    if (ch == '\\' && pos + 1 < len)
                    {
                        pos += 2;
                        continue;
                    }
                    if (ch == '"')
                        inString = false;
                    pos++;
                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                    pos++;
                }
                else if (ch == '/' && pos + 1 < len)
                {
                    if (text[pos + 1] == '/')
                        return false;
                    if (text[pos + 1] == '*')
                    {
                        inBlock = true;
                        pos += 2;
                        continue;
                    }
                    pos++;
                }
                else
                {
                    pos++;
                }
            }

            return inBlock;
        }

        private IClassificationType MapTokenType(UefiTokenKind kind) => kind switch
        {
            UefiTokenKind.SectionHeader => _sectionType,
            UefiTokenKind.Preprocessor => _preprocessorType,
            UefiTokenKind.Directive => _directiveType,
            UefiTokenKind.Comment => _commentType,
            UefiTokenKind.String => _stringType,
            UefiTokenKind.Guid => _guidType,
            UefiTokenKind.Macro => _macroType,
            UefiTokenKind.Pcd => _pcdType,
            UefiTokenKind.Number => _numberType,
            _ => _keywordType
        };
    }
}
