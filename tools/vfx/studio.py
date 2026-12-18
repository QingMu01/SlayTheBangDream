#!/usr/bin/env python3
"""启动、检查或录制 VFX Studio。"""
import argparse
import json
import math
import subprocess
import tempfile
from pathlib import Path

from studio_assets import load_clip

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / "BangDreamInSpire"
SCRATCH = ROOT / ".scratch/vfx/studio"
SCENE = "res://Studio/vfx_studio.tscn"
RECORDER = ROOT / ".agents/skills/vfx-authoring/scripts/record.sh"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["preview", "check", "record"])
    parser.add_argument("preset", nargs="?", default="standard", help="standard、surge 或 JSON 路径")
    parser.add_argument("--layout", type=Path, help="vfxtest capture 输出的布局 JSON")
    selection = parser.add_mutually_exclusive_group()
    selection.add_argument("--effect", help="用单个特效替换时间轴")
    selection.add_argument("--asset", type=Path, help=".scratch/vfx 内的本地原图或版本 JSON")
    parser.add_argument("--sequence", help="素材序列名")
    parser.add_argument("--item", type=int, help="导出清单项，0 起始")
    parser.add_argument("--scale", type=float, help="单个事件的缩放")
    parser.add_argument("--from", dest="origin", help="单个特效的起点")
    parser.add_argument("--target", help="单个特效的定位点")
    parser.add_argument("--layer", choices=["back", "front", "overlay"])
    parser.add_argument("--set", action="append", default=[], metavar="参数=值")
    parser.add_argument("--hide", help="逗号分隔 background,player,enemies,enemy0,ui,bars,intents,hand,slots,guides")
    parser.add_argument("--hide-node", action="append", help="隐藏单个特效内的相对子节点，可重复")
    parser.add_argument("--guides", action="store_true")
    parser.add_argument("--duration", type=float, help="单轮秒数")
    parser.add_argument("--fps", type=int, default=60)
    parser.add_argument("--no-build", action="store_true")
    args = parser.parse_args()
    path = Path(args.preset).resolve()
    if args.preset in ("standard", "surge"):
        path = PROJECT / "Studio" / (args.preset + ".json")
    config = json.loads(path.read_text())
    if args.layout:
        if args.layout.suffix == ".log":
            lines = args.layout.read_text(errors="replace").splitlines()
            captures = [line.split("[studio-layout] ", 1)[1] for line in lines if "[studio-layout] " in line]
            if not captures:
                parser.error("日志中没有 vfxtest capture 记录")
            layout = json.loads(captures[-1])
        else:
            layout = json.loads(args.layout.read_text())
        for key in ("player", "enemies", "zoom", "offset"):
            config[key] = layout[key]
    if args.effect:
        config["timeline"] = [{"effect": args.effect}]
    if args.asset:
        config["timeline"] = [{"asset": args.asset.resolve()}]
    overrides = (args.origin, args.target, args.layer, args.scale, args.sequence, args.item)
    if any(value is not None for value in overrides) or args.set or args.hide_node:
        if len(config["timeline"]) != 1:
            parser.error("多事件预设请在 JSON 中指定各事件参数，或用 --effect 选择单个特效")
        event = config["timeline"][0]
        if args.scale is not None:
            event["scale"] = args.scale
        if args.sequence is not None:
            event["sequence"] = args.sequence
        if args.item is not None:
            event["item"] = args.item
        if args.origin:
            event["from"] = args.origin
        if args.hide_node:
            event["hide"] = args.hide_node
        if args.target:
            event["target"] = args.target
        if args.layer:
            event["layer"] = args.layer
        for pair in args.set:
            name, sep, raw = pair.partition("=")
            if not sep or not name:
                parser.error("--set 需要 参数=JSON值")
            event.setdefault("set", {})[name] = json.loads(raw)
    for event in config["timeline"]:
        if "asset" in event:
            event["clip"] = load_clip(event.pop("asset"), event.pop("sequence", None), event.pop("item", None))
        elif "sequence" in event or "item" in event:
            parser.error("序列与清单项仅适用于本地素材")
    if args.hide:
        config["hide"] = args.hide.split(",")
    if args.guides:
        config["guides"] = True
    if args.duration is not None:
        config["duration"] = args.duration
    duration = config.get("duration", 2.5)
    speed = config.get("speed", 1)
    if not (args.fps > 0 and duration > 0 and speed > 0 and math.isfinite(duration + speed)):
        parser.error("帧率、时长、速度须为正数")
    frames = math.ceil(duration * args.fps / speed)
    SCRATCH.mkdir(parents=True, exist_ok=True)
    run = Path(tempfile.mkdtemp(prefix=path.stem + "-", dir=SCRATCH))
    config["fixed_fps"] = 0 if args.mode == "preview" else args.fps
    if args.mode == "record":
        config["loop"] = False
    resolved = run / "preset.json"
    resolved.write_text(json.dumps(config, ensure_ascii=False, indent=2, allow_nan=False) + "\n")
    project = PROJECT / "BangDreamInSpire.csproj"
    output = subprocess.check_output(["dotnet", "msbuild", project,
                                      "-getProperty:GodotExe,Sts2DataDir"], text=True)
    props = json.loads(output)["Properties"]
    godot = props["GodotExe"]
    if not args.no_build:
        subprocess.run(["dotnet", "build", project, "-c", "Debug", "-v:q",
                        f"-p:Sts2Dir={ROOT / 'bin/BuildDeploy'}",
                        f"-p:Sts2DataDir={props['Sts2DataDir']}"], check=True)
    print(f"[studio] {resolved}", flush=True)
    if args.mode == "record":
        command = ["bash", RECORDER, "-s", SCENE, "--godot", godot, "-n", str(frames),
                   "-f", str(args.fps), "-o", run / "studio.mp4", "--", resolved]
    else:
        command = [godot, "--path", PROJECT, "--log-file", run / "godot.log"]
        if args.mode == "check":
            command.extend(["--headless", "--fixed-fps", str(args.fps), "--quit-after", str(frames + 2)])
        command.extend([SCENE, "--", resolved])
    result = subprocess.run(command)
    if result.returncode:
        raise SystemExit(result.returncode)
    if args.mode == "check":
        log = (run / "godot.log").read_text()
        if "[studio] ready" not in log or "ERROR:" in log:
            raise SystemExit(f"检查失败，请查看 {run / 'godot.log'}")


if __name__ == "__main__":
    try:
        main()
    except (OSError, LookupError, ValueError, TypeError, AttributeError, subprocess.CalledProcessError) as error:
        raise SystemExit(f"[studio] {error}") from None
