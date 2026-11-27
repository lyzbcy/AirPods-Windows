"""Prepare AI-generated sequential sprites without trusting exact grid spacing.

Find whole connected characters, preserve one scale across the sequence, align
foot anchors, and reject actual canvas clipping. Source art stays outside Git.
"""
import argparse
import json
from pathlib import Path
import numpy as np
from PIL import Image
from scipy import ndimage


def prepare(source, output, grid=8, count=49, playback='forward', skip_clipped=False, cell_width=128):
    pixels = np.asarray(Image.open(source).convert('RGBA'))
    height, width = pixels.shape[:2]
    labels, _ = ndimage.label(pixels[:, :, 3] >= 128, structure=np.ones((3, 3)))
    sizes = np.bincount(labels.ravel())
    cells = {}
    for label in np.flatnonzero(sizes[1:] > 500) + 1:
        ys, xs = np.where(labels == label)
        key = (int(xs.mean() * grid / width), int(ys.mean() * grid / height))
        if key in cells:
            raise ValueError(f'Multiple character bodies in cell {key}')
        cells[key] = (int(label), xs, ys)
    frames, selected, rejected = [], [], []
    for index in range(grid ** 2):
        if len(frames) == count:
            break
        key = (index % grid, index // grid)
        if key not in cells:
            raise ValueError(f'Missing complete character in cell {key}')
        label, xs, ys = cells[key]
        x0, x1, y0, y1 = map(int, (xs.min(), xs.max(), ys.min(), ys.max()))
        if x0 <= 0 or y0 <= 0 or x1 >= width - 1 or y1 >= height - 1:
            if skip_clipped:
                rejected.append(index)
                continue
            raise ValueError(f'Character {index} is clipped at the source canvas edge')
        left, top = max(0, x0 - 3), max(0, y0 - 3)
        right, bottom = min(width, x1 + 4), min(height, y1 + 4)
        crop = pixels[top:bottom, left:right].copy()
        body = labels[top:bottom, left:right] == label
        keep = ndimage.binary_dilation(body, iterations=3)
        fringe = (crop[:, :, 0] > 180) & (crop[:, :, 1] < 60) & (crop[:, :, 2] < 70) & (crop[:, :, 3] < 128)
        crop[:, :, 3][~keep | fringe] = 0
        feet = xs[ys >= y1 - max(2, round((y1 - y0) * .07))]
        anchor = float(feet.mean()) - left
        frames.append((Image.fromarray(crop), anchor, y1 - top, y1 - y0 + 1))
        selected.append(index)
    if len(frames) != count:
        raise ValueError('Not enough complete source frames')
    scale = min(110 / max(frame[3] for frame in frames),
                min((cell_width / 2 - 7) / max(anchor, image.width - anchor) for image, anchor, _, _ in frames))
    aligned, anchors = [], []
    for image, anchor, baseline, _ in frames:
        resized = image.resize((round(image.width * scale), round(image.height * scale)), Image.Resampling.LANCZOS)
        left, top = round(cell_width / 2 - anchor * scale), round(119 - baseline * scale)
        if left < 0 or top < 0 or left + resized.width > cell_width or top + resized.height > 128:
            raise ValueError('Aligned frame exceeds its output cell')
        canvas = Image.new('RGBA', (cell_width, 128))
        canvas.alpha_composite(resized, (left, top))
        aligned.append(canvas)
        anchors.append((round(left + anchor * scale, 2), round(top + baseline * scale, 2)))
    if len({frame.tobytes() for frame in aligned}) != count:
        raise ValueError('Sequence contains duplicate frames')
    side = int(np.ceil(np.sqrt(count)))
    sheet = Image.new('RGBA', (side * cell_width, side * 128))
    for index, frame in enumerate(aligned):
        sheet.alpha_composite(frame, (index % side * cell_width, index // side * 128))
    output = Path(output)
    output.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(str(output) + '-sheet.webp', lossless=True)
    order = list(range(count))
    if playback == 'pingpong':
        order += list(range(count - 2, 0, -1))
    # A flat background makes the animation readable in viewers that mishandle
    # transparent RGB channels. The production sheet keeps its original alpha.
    previews = []
    for index in order:
        background = Image.new('RGBA', (cell_width, 128), '#fff7df')
        background.alpha_composite(aligned[index])
        previews.append(background.convert('RGB'))
    previews[0].save(str(output) + '-preview.gif', save_all=True,
                     append_images=previews[1:], duration=50, loop=0, disposal=2)
    previews[0].save(str(output) + '-still.png')
    contact = Image.new('RGBA', sheet.size, '#fff7df')
    contact.alpha_composite(sheet)
    contact.convert('RGB').save(str(output) + '-contact.png')
    report = dict(frames=count, unique=count, playbackFrames=len(order), playback=playback, cellWidth=cell_width, cellHeight=128,
                  selectedSourceIndices=selected, rejectedClippedSourceIndices=rejected,
                  fps=20, scale=scale, uniformScale=True,
                  anchorXRange=[min(x for x, y in anchors), max(x for x, y in anchors)],
                  baselineRange=[min(y for x, y in anchors), max(y for x, y in anchors)],
                  selectedSourceFramesClipped=False, installed=False, continuityVerified=False)
    Path(str(output) + '-report.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--grid', type=int, default=8)
    parser.add_argument('--count', type=int, default=49)
    parser.add_argument('--playback', choices=['forward', 'pingpong'], default='forward')
    parser.add_argument('--skip-clipped', action='store_true', help='Discard canvas-clipped frames and record the source indices')
    parser.add_argument('--cell-width', type=int, default=128, help='Wider cells retain long hair and running stride without shrinking the actor')
    args = parser.parse_args()
    if args.grid < 1 or not 1 <= args.count <= args.grid ** 2:
        parser.error('The frame count must fit inside the source grid')
    if args.cell_width not in (128, 160, 192, 224, 256):
        parser.error('Use a supported cell width from 128 to 256')
    print(json.dumps(prepare(args.source, args.output, args.grid, args.count, args.playback, args.skip_clipped, args.cell_width)))
