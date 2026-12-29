"""Encode the captured application frames, never the desktop. Requires PyAV/Pillow with H.264 support."""
import argparse, csv
from fractions import Fraction
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
import av

parser = argparse.ArgumentParser()
parser.add_argument("frames", type=Path)
parser.add_argument("movie", type=Path)
parser.add_argument("--font", required=True, type=Path, help="Path to a Chinese TrueType font, e.g. msyh.ttc")
args = parser.parse_args()
font = ImageFont.truetype(str(args.font), 23)
small = ImageFont.truetype(str(args.font), 17)
scenes = [
    (0, "监控面板", "先看健康度、温度和累计读写"),
    (3, "放大一张图", "单独查看读取速率的变化"),
    (7, "回到三图", "悬停时，三条曲线对齐到同一时刻"),
    (11, "切换硬盘", "切换后查看该盘自己的记录"),
    (13, "设备详情", "序列号默认打码"),
    (16, "采集设置", "可以选择合适的 SMART 采集间隔"),
    (18, "切换主题", "浅色与深色使用同一组指标"),
    (20, "回到监控", "切换 SMART 原始值的进制"),
]
fps, width, height = 12, 1184, 864
with (args.frames/"timestamps.csv").open() as stream:
    rows = list(csv.DictReader(stream))
assert len(rows)==288 and all(int(r["frame"])==i for i,r in enumerate(rows))
times = [int(r["elapsed_ms"])/1000 for r in rows]
assert all(a < b for a,b in zip(times,times[1:]))
assert abs(times[-1]-times[0]-24)<0.8, "Source did not sustain capture cadence"
args.movie.parent.mkdir(parents=True, exist_ok=True)
with av.open(str(args.movie), "w", options={"movflags":"+faststart"}) as out:
    track=out.add_stream("libx264", rate=fps, options={"threads":"1","preset":"veryfast","crf":"17","g":"48"})
    track.width=width; track.height=height; track.pix_fmt="yuv420p"; track.codec_context.thread_count=1
    for i in range(len(rows)):
        with Image.open(args.frames/f"{i:04d}.jpg") as actual:
            assert actual.size==(width,800)
            result=Image.new("RGB",(width,height),(22,30,42))
            result.paste(actual,(0,0))
        k=max(j for j,(when,*_) in enumerate(scenes) if when<=i/fps)
        _,action,explanation=scenes[k]
        d=ImageDraw.Draw(result)
        d.text((18,819),f"{k+1:02d} / {len(scenes):02d}",font=small,fill=(139,194,233))
        end=d.text((102,812),action,font=font,fill=(245,248,251))
        left=122+int(d.textlength(action,font=font))
        d.text((left,818),explanation,font=small,fill=(209,222,237))
        d.text((width-18,824),"WPF 界面实录  ·  合成数据",anchor="rm",font=small,fill=(174,197,217))
        d.rectangle((0,height-3,(width-1)*(i+1)/len(rows),height-1),fill=(110,185,225))
        frame=av.VideoFrame.from_image(result);frame.pts=i;frame.time_base=Fraction(1,fps)
        for packet in track.encode(frame):out.mux(packet)
    for packet in track.encode():out.mux(packet)
with av.open(str(args.movie),"r") as chk:
    video=chk.streams.video[0]; video.codec_context.thread_count=1
    assert len(chk.streams)==1 and video.width==width and video.height==height
    assert sum(1 for f in chk.decode(video))==len(rows)
    assert abs(chk.duration/1_000_000-24)<0.05
    print(f"Verified {len(rows)} H.264 frames, no audio, {width}x{height}, 24 seconds.")
