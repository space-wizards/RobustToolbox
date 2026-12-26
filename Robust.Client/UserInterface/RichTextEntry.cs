using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Collections;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Robust.Client.UserInterface
{
    /// <summary>
    ///     Used by <see cref="OutputPanel"/> and <see cref="RichTextLabel"/> to handle rich text layout.
    ///     Note that if this text is ever removed or modified without removing the owning control,
    ///     then <see cref="RemoveControls"/> should be called to ensure that any controls that were added by this
    ///     entry are also removed.
    /// </summary>
    internal struct RichTextEntry
    {
        public static readonly Type[] DefaultTags =
        [
            typeof(BoldItalicTag),
            typeof(BoldTag),
            typeof(BulletTag),
            typeof(ColorTag),
            typeof(HeadingTag),
            typeof(ItalicTag)
        ];

        private readonly Color _defaultColor;
        private readonly Type[]? _tagsAllowed;
        private readonly Control _parent;

        public readonly FormattedMessage Message;

        /// <summary>
        ///     The vertical size of this entry, in pixels.
        /// </summary>
        public int Height;

        /// <summary>
        ///     The horizontal size of this entry, in pixels.
        /// </summary>
        public int Width;

        /// <summary>
        ///     The combined text indices in the message's text tags to put line breaks.
        /// </summary>
        public ValueList<int> LineBreaks;

        /// <summary>
        ///     The width of each line in the entry text.
        /// </summary>
        public ValueList<int> LineWidths;

        public readonly Dictionary<int, Control>? Controls;

        public RichTextEntry(
            FormattedMessage message,
            Control parent,
            MarkupTagManager tagManager,
            Color? defaultColor = null) : this(message, parent, tagManager, DefaultTags, defaultColor)
        {
            // RichTextEntry constructor but with DefaultTags
        }

        public RichTextEntry(FormattedMessage message, Control parent, MarkupTagManager tagManager, Type[]? tagsAllowed, Color? defaultColor = null)
        {
            Message = message;
            Height = 0;
            Width = 0;
            LineBreaks = default;
            LineWidths = default;
            _defaultColor = defaultColor ?? new(200, 200, 200);
            _tagsAllowed = tagsAllowed;
            _parent = parent;
            Controls = GetControls(parent, tagManager);
        }

        private readonly Dictionary<int, Control>? GetControls(Control parent, MarkupTagManager tagManager)
        {
            Dictionary<int, Control>? tagControls = null;
            var nodeIndex = -1;

            foreach (var node in Message)
            {
                nodeIndex++;

                if (node.Name == null)
                    continue;

                if (!tagManager.TryGetMarkupTagHandler(node.Name, _tagsAllowed, out var handler) || !handler.TryCreateControl(node, out var control))
                    continue;

                // Markup tag handler instances are shared across controls. We need to ensure that the hanlder doesn't
                // store state information and return the same control for each rich text entry.
                DebugTools.Assert(handler.TryCreateControl(node, out var other) && other != control);

                parent.Children.Add(control);
                tagControls ??= new Dictionary<int, Control>();
                tagControls.Add(nodeIndex, control);
            }

            return tagControls;
        }

        // TODO RICH TEXT
        // Somehow ensure that this **has** to be called when removing rich text from some control.
        /// <summary>
        /// Remove all owned controls from their parents.
        /// </summary>
        public readonly void RemoveControls()
        {
            if (Controls == null)
                return;

            foreach (var ctrl in Controls.Values)
            {
                ctrl.Orphan();
            }
        }

        /// <summary>
        ///     Recalculate line dimensions and where it has line breaks for word wrapping.
        /// </summary>
        /// <param name="tagManager">MarkupTagManager</param>
        /// <param name="defaultFont">The font being used for display.</param>
        /// <param name="maxSizeX">The maximum horizontal size of the container of this entry.</param>
        /// <param name="uiScale"></param>
        /// <param name="lineHeightScale"></param>
        public RichTextEntry Update(MarkupTagManager tagManager, Font defaultFont, float maxSizeX, float uiScale, float lineHeightScale = 1)
        {
            // This method is gonna suck due to complexity.
            // Bear with me here.
            // I am so deeply sorry for the person adding stuff to this in the future.

            Height = defaultFont.GetHeight(uiScale);
            LineBreaks.Clear();

            int? breakLine;
            var wordWrap = new WordWrap(maxSizeX);
            var context = new MarkupDrawingContext(_parent);
            context.Font.Push(defaultFont);
            context.Color.Push(_defaultColor);

            // Go over every node.
            // Nodes can change the markup drawing context and return additional text.
            // It's also possible for nodes to return inline controls. They get treated as one large rune.
            var nodeIndex = -1;
            foreach (var node in Message)
            {
                nodeIndex++;
                var text = ProcessNode(tagManager, node, context, _tagsAllowed);

                if (!context.Font.TryPeek(out var font))
                    font = defaultFont;

                // And go over every character.
                foreach (var rune in text.EnumerateRunes())
                {
                    if (ProcessRune(ref this, rune, out breakLine))
                        continue;

                    // Uh just skip unknown characters I guess.
                    if (!font.TryGetCharMetrics(rune, uiScale, out var metrics))
                        continue;

                    if (ProcessMetric(ref this, metrics, out breakLine))
                        return this;
                }

                if (Controls == null || !Controls.TryGetValue(nodeIndex, out var control))
                    continue;

                control.Measure(new Vector2(maxSizeX, Height));

                var desiredSize = control.DesiredPixelSize;
                var controlMetrics = new CharMetrics(
                    0,
                    0,
                    desiredSize.X,
                    desiredSize.X,
                    desiredSize.Y);

                if (ProcessMetric(ref this, controlMetrics, out breakLine))
                    return this;
            }

            Width = wordWrap.FinalizeText(out breakLine);
            CheckLineBreak(ref this, breakLine);

            CalculateLineWidths(ref this, tagManager, context, defaultFont, uiScale);

            return this;

            bool ProcessRune(ref RichTextEntry src, Rune rune, out int? outBreakLine)
            {
                wordWrap.NextRune(rune, out breakLine, out var breakNewLine, out var skip);
                CheckLineBreak(ref src, breakLine);
                CheckLineBreak(ref src, breakNewLine);
                outBreakLine = breakLine;
                return skip;
            }

            bool ProcessMetric(ref RichTextEntry src, CharMetrics metrics, out int? outBreakLine)
            {
                wordWrap.NextMetrics(metrics, out breakLine, out var abort);
                CheckLineBreak(ref src, breakLine);
                outBreakLine = breakLine;
                return abort;
            }

            void CheckLineBreak(ref RichTextEntry src, int? line)
            {
                if (line is { } l)
                {
                    src.LineBreaks.Add(l);
                    if (!context.Font.TryPeek(out var font))
                        font = defaultFont;

                    src.Height += GetLineHeight(font, uiScale, lineHeightScale);
                }
            }
        }

        internal readonly void HideControls()
        {
            if (Controls == null)
                return;

            foreach (var control in Controls.Values)
            {
                control.Visible = false;
            }
        }

        private void CalculateLineWidths(
            ref RichTextEntry entry,
            MarkupTagManager tagManager,
            MarkupDrawingContext context,
            Font defaultFont,
            float uiScale)
        {
            entry.LineWidths.Clear();
            entry.LineWidths.Add(0);

            // Unbalanced tags from word-wrap pass can leave it with cooked entries so reset it the same way DrawPass does.
            context.Clear();
            context.Font.Push(defaultFont);
            context.Color.Push(entry._defaultColor);

            var globalBreakCounter = 0;
            var lineBreakIndex = 0;
            var currentLine = 0;
            var nodeIndex = -1;

            foreach (var node in entry.Message)
            {
                nodeIndex++;
                var text = ProcessNode(tagManager, node, context, entry._tagsAllowed);
                if (!context.Font.TryPeek(out var font))
                    font = defaultFont;

                foreach (var rune in text.EnumerateRunes())
                {
                    if (lineBreakIndex < entry.LineBreaks.Count &&
                        entry.LineBreaks[lineBreakIndex] == globalBreakCounter)
                    {
                        currentLine += 1;
                        entry.LineWidths.Add(0);
                        lineBreakIndex += 1;
                    }

                    if (font.TryGetCharMetrics(rune, uiScale, out var metrics))
                        entry.LineWidths[currentLine] += metrics.Advance;

                    globalBreakCounter += 1;
                }

                if (entry.Controls == null || !entry.Controls.TryGetValue(nodeIndex, out var control))
                    continue;

                if (lineBreakIndex < entry.LineBreaks.Count &&
                    entry.LineBreaks[lineBreakIndex] == globalBreakCounter)
                {
                    currentLine += 1;
                    entry.LineWidths.Add(0);
                    lineBreakIndex += 1;
                }

                control.Measure(new Vector2(entry.Width, entry.Height));
                entry.LineWidths[currentLine] += control.DesiredPixelSize.X;
            }
        }

        public readonly void Draw(
            MarkupTagManager tagManager,
            DrawingHandleBase handle,
            Font defaultFont,
            UIBox2 drawBox,
            float verticalOffset,
            MarkupDrawingContext context,
            float uiScale,
            float lineHeightScale = 1,
            TextOutline? outline = null,
            RichTextLabel.AlignMode align = RichTextLabel.AlignMode.Left)
        {
            if (outline is { } outlineSettings)
            {
                DrawPass(
                    tagManager,
                    handle,
                    defaultFont,
                    drawBox,
                    verticalOffset,
                    context,
                    uiScale,
                    lineHeightScale,
                    outlineSettings,
                    arrangeControls: false,
                    align);
            }

            DrawPass(
                tagManager,
                handle,
                defaultFont,
                drawBox,
                verticalOffset,
                context,
                uiScale,
                lineHeightScale,
                outline: null,
                arrangeControls: true,
                align);
        }

        private readonly void DrawPass(
            MarkupTagManager tagManager,
            DrawingHandleBase handle,
            Font defaultFont,
            UIBox2 drawBox,
            float verticalOffset,
            MarkupDrawingContext context,
            float uiScale,
            float lineHeightScale,
            TextOutline? outline,
            bool arrangeControls,
            RichTextLabel.AlignMode align)
        {
            context.Clear();
            context.Color.Push(_defaultColor);
            context.Font.Push(defaultFont);

            var globalBreakCounter = 0;
            var lineBreakIndex = 0;
            var currentLine = 0;
            var widths = LineWidths;
            var baseLine = drawBox.TopLeft + new Vector2(GetAlignedOffset(currentLine), defaultFont.GetAscent(uiScale) + verticalOffset);
            var controlYAdvance = 0f;
            var hasOutline = outline.HasValue;
            var outlineSettings = outline.GetValueOrDefault();

            var spaceRune = new Rune(' ');

            var nodeIndex = -1;
            foreach (var node in Message)
            {
                nodeIndex++;
                var text = ProcessNode(tagManager, node, context, _tagsAllowed);
                if (!context.Color.TryPeek(out var color) || !context.Font.TryPeek(out var font))
                {
                    color = _defaultColor;
                    font = defaultFont;
                }

                if (!context.BackgroundColor.TryPeek(out var backgroundColor))
                    backgroundColor = null;

                if (backgroundColor is Color bg)
                {
                    var runeCounter = 0;
                    var lineNumber = 0;
                    var lineWidth = 0f;
                    foreach (var rune in text.EnumerateRunes())
                    {
                        if (lineNumber < LineBreaks.Count &&
                            LineBreaks[lineNumber] == runeCounter)
                        {
                            if (handle is DrawingHandleWorld worldhandle)
                                worldhandle.DrawRect(new(
                                                         drawBox.Left + GetAlignedOffset(lineNumber),
                                                         lineNumber * GetLineHeight(font, uiScale, lineHeightScale),
                                                         drawBox.Left + GetAlignedOffset(lineNumber) + lineWidth,
                                                         (lineNumber + 1) * GetLineHeight(font, uiScale, lineHeightScale)), bg);
                            else if (handle is DrawingHandleScreen screenhandle)
                                screenhandle.DrawRect(new(
                                                         drawBox.Left + GetAlignedOffset(lineNumber),
                                                         lineNumber * GetLineHeight(font, uiScale, lineHeightScale),
                                                         drawBox.Left + GetAlignedOffset(lineNumber) + lineWidth,
                                                         (lineNumber + 1) * GetLineHeight(font, uiScale, lineHeightScale)), bg);
                            lineNumber += 1;
                            lineWidth = 0;
                        }
                        if (font.TryGetCharMetrics(rune, uiScale, out var metric))
                        {
                            lineWidth += metric.Advance;
                        }
                        runeCounter += 1;
                    }
                    // Draw leftover.
                    if (lineWidth > 0.0)
                    {
                            if (handle is DrawingHandleWorld worldhandle)
                                worldhandle.DrawRect(new(
                                                         drawBox.Left + GetAlignedOffset(lineNumber),
                                                         lineNumber * GetLineHeight(font, uiScale, lineHeightScale),
                                                         drawBox.Left + GetAlignedOffset(lineNumber) + lineWidth,
                                                         (lineNumber + 1) * GetLineHeight(font, uiScale, lineHeightScale)), bg);
                            else if (handle is DrawingHandleScreen screenhandle)
                                screenhandle.DrawRect(new(
                                                         drawBox.Left + GetAlignedOffset(lineNumber),
                                                         lineNumber * GetLineHeight(font, uiScale, lineHeightScale),
                                                         drawBox.Left + GetAlignedOffset(lineNumber) + lineWidth,
                                                         (lineNumber + 1) * GetLineHeight(font, uiScale, lineHeightScale)), bg);
                    }
                }

                foreach (var rune in text.EnumerateRunes())
                {
                    bool skipSpaceBaseline = false;

                    if (lineBreakIndex < LineBreaks.Count &&
                        LineBreaks[lineBreakIndex] == globalBreakCounter)
                    {

                        currentLine += 1;
                        baseLine = new Vector2(drawBox.Left + GetAlignedOffset(currentLine), baseLine.Y + GetLineHeight(font, uiScale, lineHeightScale) + controlYAdvance);
                        controlYAdvance = 0;
                        lineBreakIndex += 1;

                        // The baseline calc is kind of messed up, the newline is After the space but the space is being drawn after doing the newline
                        // Which means if this metric Ends on a space, the next metric will use the wrong baseline when it starts, for some reason ..
                        if (rune == spaceRune)
                            skipSpaceBaseline = true;
                    }

                    var advance = hasOutline
                        ? font.DrawCharOutline(handle, rune, baseLine, uiScale, outlineSettings)
                        : font.DrawChar(handle, rune, baseLine, uiScale, color);

                    if (!skipSpaceBaseline)
                        baseLine += new Vector2(advance, 0);

                    globalBreakCounter += 1;
                }

                if (Controls == null || !Controls.TryGetValue(nodeIndex, out var control))
                    continue;

                var invertedScale = 1f / uiScale;
                if (arrangeControls)
                {
                    // Controls may have been previously hidden via HideControls due to being "out-of frame".
                    // If this ever gets replaced with RectClipContents / scissor box testing, this can be removed.
                    control.Visible = true;
                    control.Measure(new Vector2(Width, Height));
                    control.Arrange(UIBox2.FromDimensions(
                        baseLine.X * invertedScale,
                        (baseLine.Y - defaultFont.GetAscent(uiScale)) * invertedScale,
                        control.DesiredSize.X,
                        control.DesiredSize.Y
                    ));
                }
                else
                {
                    // The outline pass still needs the control's advance to place later glyphs correctly.
                    control.Measure(new Vector2(Width, Height));
                }

                var advanceX = control.DesiredPixelSize.X;
                controlYAdvance = Math.Max(0f, (control.DesiredPixelSize.Y - GetLineHeight(font, uiScale, lineHeightScale)) * invertedScale);
                baseLine += new Vector2(advanceX, 0);
            }

            float GetAlignedOffset(int lineIndex)
            {
                if (lineIndex < 0 || lineIndex >= widths.Count)
                    return 0f;

                var remainingWidth = drawBox.Width - widths[lineIndex];
                if (remainingWidth <= 0)
                    return 0f;

                var offset = align switch
                {
                    RichTextLabel.AlignMode.Right => remainingWidth,
                    RichTextLabel.AlignMode.Center or RichTextLabel.AlignMode.Fill => remainingWidth / 2f,
                    _ => 0f,
                };

                return MathF.Floor(offset);
            }
        }

        private static string ProcessNode(MarkupTagManager tagManager, MarkupNode node, MarkupDrawingContext context, Type[]? tagsAllowed)
        {
            // If a nodes name is null it's a text node.
            if (node.Name == null)
                return node.Value.StringValue ?? "";

            //Skip the node if there is no markup tag for it.
            if (!tagManager.TryGetMarkupTagHandler(node.Name, tagsAllowed, out var tag))
                return "";

            if (!node.Closing)
            {
                tag.PushDrawContext(node, context);
                return tag.TextBefore(node);
            }

            tag.PopDrawContext(node, context);
            return tag.TextAfter(node);
        }

        private static int GetLineHeight(Font font, float uiScale, float lineHeightScale)
        {
            var height = font.GetLineHeight(uiScale);
            return (int)(height * lineHeightScale);
        }
    }
}
