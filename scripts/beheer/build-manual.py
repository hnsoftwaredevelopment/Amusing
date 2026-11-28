"""Build the published manual from its Markdown source. Requires reportlab and Pillow."""
from pathlib import Path
import re
import shutil
from html import escape
from reportlab.lib import colors
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Image, PageBreak

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / 'docs/handleiding/Handleiding-Amusing.md'
TARGET = ROOT / 'Amusing/Documentation/Handleiding-Amusing.pdf'
BLUE = colors.HexColor('#004b80')
YELLOW = colors.HexColor('#ffc400')


def font(name, windows, linux):
    candidates = [Path('C:/Windows/Fonts') / windows, Path('/usr/share/fonts/truetype/dejavu') / linux]
    path = next((p for p in candidates if p.exists()), None)
    if path is None:
        raise RuntimeError('Install Segoe UI or DejaVu Sans before building the manual.')
    pdfmetrics.registerFont(TTFont(name, str(path)))


def inline(text):
    text = escape(text)
    text = re.sub(r'\*\*(.+?)\*\*', r'<b>\1</b>', text)
    return re.sub(r'https://[a-zA-Z0-9./?=_-]+', lambda m: f'<link href="{m[0]}" color="#004b80">{m[0]}</link>', text)


def decorate(canvas, doc):
    canvas.saveState()
    canvas.setFillColor(YELLOW)
    canvas.rect(0, A4[1] - 12, A4[0], 12, fill=1, stroke=0)
    canvas.setFont('Manual', 9)
    canvas.setFillColor(BLUE)
    canvas.drawString(44, A4[1] - 32, 'AMUSING HENGELO  /  HANDLEIDING ORGANISATIE')
    canvas.setStrokeColor(colors.HexColor('#d4dce3'))
    canvas.line(44, 39, A4[0] - 44, 39)
    canvas.setFont('Manual', 8)
    canvas.drawString(44, 25, 'Beheer en Mijn  |  28 november 2026')
    canvas.drawRightString(A4[0] - 44, 25, str(doc.page))
    canvas.restoreState()


class ManualDoc(SimpleDocTemplate):
    def afterFlowable(self, flowable):
        if isinstance(flowable, Paragraph) and flowable.style.name == 'heading':
            key = f'page-{self.page}'
            self.canv.bookmarkPage(key)
            self.canv.addOutlineEntry(flowable.getPlainText(), key, level=0)


def main():
    font('Manual', 'segoeui.ttf', 'DejaVuSans.ttf')
    font('ManualBold', 'segoeuib.ttf', 'DejaVuSans-Bold.ttf')
    pdfmetrics.registerFontFamily('Manual', normal='Manual', bold='ManualBold', italic='Manual', boldItalic='ManualBold')
    styles = {
        'body': ParagraphStyle('body', fontName='Manual', fontSize=10.5, leading=15, spaceAfter=9, textColor=colors.HexColor('#263942')),
        'heading': ParagraphStyle('heading', fontName='ManualBold', fontSize=23, leading=29, textColor=BLUE, spaceAfter=17, keepWithNext=True),
        'sub': ParagraphStyle('sub', fontName='ManualBold', fontSize=13, leading=18, textColor=BLUE, spaceBefore=8, spaceAfter=8, keepWithNext=True),
        'caption': ParagraphStyle('caption', fontName='Manual', fontSize=8.5, leading=12, textColor=colors.HexColor('#526675'), spaceAfter=12),
        'list': ParagraphStyle('list', fontName='Manual', fontSize=10.5, leading=15, leftIndent=17, firstLineIndent=-13, spaceAfter=6),
    }
    story, pending = [], []

    def flush():
        if pending:
            story.append(Paragraph(inline(' '.join(pending)), styles['body']))
            pending.clear()

    for line in SOURCE.read_text(encoding='utf-8').splitlines():
        if not line.strip():
            flush()
        elif line == '---':
            flush()
            story.append(PageBreak())
        elif line.startswith('# '):
            flush()
            story.append(Paragraph(inline(line[2:]), styles['heading']))
        elif line.startswith('## ') or line.startswith('### '):
            flush()
            story.append(Paragraph(inline(line.lstrip('# ')), styles['sub']))
        elif match := re.fullmatch(r'!\[(.+)\]\((.+)\)', line):
            flush()
            image_path = (SOURCE.parent / match[2]).resolve()
            if not image_path.is_relative_to(SOURCE.parent.resolve()):
                raise ValueError('Screenshot path must stay inside the manual directory.')
            picture = Image(str(image_path))
            scale = min((A4[0] - 88) / picture.drawWidth, 215 / picture.drawHeight)
            picture.drawHeight *= scale
            picture.drawWidth *= scale
            story.extend([Spacer(1, 5), picture, Spacer(1, 5), Paragraph(inline(match[1]), styles['caption'])])
        elif line.startswith('- ') or re.match(r'^\d+\. ', line):
            flush()
            story.append(Paragraph(inline('•  ' + line[2:] if line.startswith('- ') else line), styles['list']))
        else:
            pending.append(line)
    flush()
    TARGET.parent.mkdir(parents=True, exist_ok=True)
    doc = ManualDoc(str(TARGET), pagesize=A4, leftMargin=44, rightMargin=44, topMargin=58, bottomMargin=52,
                    title='Handleiding Amusing - Beheer en Mijn', author='Amusing Hengelo', pageCompression=1)
    doc.build(story, onFirstPage=decorate, onLaterPages=decorate)
    output = ROOT / 'output/pdf/Handleiding-Amusing.pdf'
    output.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(TARGET, output)
    print(f'PDF generated: {TARGET}')


if __name__ == '__main__':
    main()
