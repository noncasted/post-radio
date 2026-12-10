"""Render a Post Radio Short from local media and an edit plan."""

import argparse
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

FPS = 30
FADE_FRAMES = 14
HEADER = """[Script Info]
ScriptType: v4.00+
PlayResX: 1080
PlayResY: 1920
WrapStyle: 2
ScaledBorderAndShadow: yes

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Lyric,Liberation Sans,68,&H00EFECE5,&H00EFECE5,&H2814100E,&H6014100E,-1,0,0,0,100,100,0,0,1,4,2,2,80,150,500,1
Style: Track,Liberation Sans,53,&H00EDEAE2,&H00EDEAE2,&H5014100E,&H6014100E,-1,0,0,0,100,100,0,0,1,3,1,7,92,130,248,1
Style: Brand,Liberation Sans,29,&H008FD0FF,&H008FD0FF,&H5014100E,&H6014100E,-1,0,0,0,100,100,2.4,0,1,2,0,7,92,130,201,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""


def stamp(value):
    minutes, rest = divmod(value, 6000)
    hours, minutes = divmod(minutes, 60)
    seconds, fraction = divmod(rest, 100)
    return f"{hours}:{minutes:02}:{seconds:02}.{fraction:02}"


def event(start, stop, style, text):
    return f"Dialogue: 0,{stamp(start)},{stamp(stop)},{style},,0,0,0,,{text}\n"


def safe_text(text):
    if any(char in text for char in "\n\r{}\\"):
        raise ValueError(f"Caption contains an ASS control character: {text!r}")
    return text


def captions(plan, duration):
    origin = plan["start"]
    final = round(duration * 100)
    lines = plan["lines"]
    starts = [max(0, round((words[0]["start"] - origin) * 100) - 5) for words in lines]
    title_end = min(365, final)
    result = [HEADER, event(0, title_end, "Brand", r"{\fad(100,320)}POST RADIO"),
              event(0, title_end, "Track", r"{\fad(100,320)}" + safe_text(plan["trackName"]))]
    previous_end = 0
    for words, start, next_start in zip(lines, starts, starts[1:] + [final]):
        if any(not origin <= w["start"] <= w["end"] <= plan["end"] for w in words):
            raise ValueError("A caption word falls outside the audio cut")
        if any(left["start"] > right["start"] for left, right in zip(words, words[1:])):
            raise ValueError("Caption words must be ordered by start time")
        spoken_end = round((words[-1]["end"] - origin) * 100)
        stop = next_start if next_start - spoken_end <= 45 else min(next_start, spoken_end + 22)
        if not previous_end <= start < stop <= final:
            raise ValueError("Caption lines must be ordered and have positive duration")
        previous_end = stop
        changes = [start] + [min(stop, max(start, round((w["start"] - origin) * 100)))
                             for w in words[1:]] + [stop]
        labels = [safe_text(w["text"]) for w in words]
        for index, (left, right) in enumerate(zip(changes, changes[1:])):
            if left < right:
                highlighted = labels.copy()
                highlighted[index] = r"{\c&H84D5FF&}" + highlighted[index] + r"{\c}"
                result.append(event(left, right, "Lyric", r"{\an2\pos(540,1515)}" + " ".join(highlighted)))
    return "".join(result)


def ffmpeg(work, *args):
    subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-nostdin", "-y",
                    *map(str, args)], cwd=work, check=True)


def crop_frame(work, source, destination, position, trim_bottom):
    if not 0 <= position <= 1 or trim_bottom < 0:
        raise ValueError("Invalid image crop")
    trim = f"crop=iw:ih-{trim_bottom}:0:0," if trim_bottom else ""
    crop = f"crop='min(iw,ih*9/16)':'min(ih,iw*16/9)':'(iw-ow)*{position}':'(ih-oh)/2'"
    gradient = ("color=c=black@0.0:s=270x48:r=30,format=rgba,"
                "geq=r=0:g=0:b=0:a='116*(pow(abs((2*X+1)/W-1),2.1)+0.16*pow(abs((2*Y+1)/H-1),3))',"
                "scale=1080:1920:flags=bilinear,format=rgba")
    graph = (f"[0:v]{trim}{crop},scale=1080:1920:flags=lanczos,setsar=1[photo];"
             f"{gradient}[shade];[photo][shade]overlay=shortest=1,format=rgb24")
    ffmpeg(work, "-i", source, "-filter_complex_threads", 2, "-filter_complex", graph,
           "-frames:v", 1, "-update", 1, destination)


def render_segments(work, frames, bounds):
    concat = []
    for index, image in enumerate(frames):
        count = bounds[index + 1] - bounds[index]
        filename = f"shot-{index:02}.mp4"
        inputs = ["-loop", 1, "-framerate", FPS, "-i", image]
        if index + 1 < len(frames):
            fade = min(FADE_FRAMES, count - 1)
            offset = (count - fade - 1) / FPS
            inputs += ["-loop", 1, "-framerate", FPS, "-i", frames[index + 1]]
            filters = ["-filter_complex_threads", 2, "-filter_complex",
                       "[0:v]format=yuv444p[a];[1:v]format=yuv444p[b];"
                       f"[a][b]xfade=transition=fade:duration={fade/FPS:.6f}:offset={offset:.6f},format=yuv420p"]
        else:
            filters = ["-vf", "format=yuv420p"]
        ffmpeg(work, *inputs, *filters, "-frames:v", count, "-an", "-c:v", "libx264",
               "-threads", 6, "-preset", "veryfast", "-crf", 17, filename)
        concat.append(f"file '{filename}'")
    (work / "concat.txt").write_text("\n".join(concat) + "\n", encoding="utf-8")


def render(plan_path, destination):
    plan = json.loads(plan_path.read_text(encoding="utf-8"))
    duration = plan["end"] - plan["start"]
    if plan["start"] < 0 or duration < 1:
        raise ValueError("The audio cut must start at or after 0 and last at least one second")
    shots = plan["shots"]
    bounds = [round(shot["at"] * FPS) for shot in shots] + [round(duration * FPS)]
    if not shots or shots[0]["at"] != 0 or any(b - a < 2 for a, b in zip(bounds, bounds[1:])):
        raise ValueError("Shots must start at 0 and use strictly increasing start times")
    destination.mkdir(parents=True, exist_ok=True)
    for name in ("short.mp4", "short.webm"):
        if (destination / name).exists():
            raise FileExistsError(destination / name)
    media_root = plan_path.parent
    with TemporaryDirectory(prefix="post-radio-short-", dir=destination) as folder:
        work = Path(folder)
        (work / "captions.ass").write_text(captions(plan, duration), encoding="utf-8")
        frames = []
        for index, shot in enumerate(shots):
            frame = f"frame-{index:02}.png"
            crop_frame(work, media_root / shot["file"], frame, float(shot.get("position", 0.5)),
                       int(shot.get("trimBottom", 0)))
            frames.append(frame)
        render_segments(work, frames, bounds)
        ffmpeg(work, "-f", "concat", "-safe", 0, "-i", "concat.txt", "-ss", plan["start"],
               "-i", media_root / plan["audio"], "-map", "0:v:0", "-map", "1:a:0", "-t", f"{duration:.6f}",
               "-vf", "ass=captions.ass", "-af",
               f"afade=t=in:st=0:d=0.035,afade=t=out:st={duration-0.30:.6f}:d=0.30",
               "-c:v", "libx264", "-threads", 6, "-preset", "fast", "-crf", 19, "-pix_fmt", "yuv420p",
               "-c:a", "aac", "-b:a", "192k", "-ar", 48000, "-movflags", "+faststart", "short.mp4")
        ffmpeg(work, "-i", "short.mp4", "-vf", "scale=720:1280", "-c:v", "libvpx-vp9", "-b:v", 0,
               "-crf", 28, "-deadline", "realtime", "-cpu-used", 5, "-row-mt", 1, "-threads", 8,
               "-c:a", "libopus", "-b:a", "128k", "short.webm")
        for name in ("short.mp4", "short.webm"):
            (destination / name).hardlink_to(work / name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    render(args.plan.resolve(), args.output.resolve())
