#!/usr/bin/env python3
"""启动、检查或录制 VFX Studio。"""
import argparse
import json
import math
import subprocess
import sys
import tempfile
from pathlib import Path

sys.dont_write_bytecode = True
from studio_assets import load_clip

ROOT = Path(__file__).resolve().parents[2]
PROJECTS = {
    "core": ("BangDreamInSpire", "BangDreamInSpire.csproj"),
    "content": ("ItsCrychic", "ItsCrychic.csproj"),
}
SCRATCH = ROOT / ".scratch/vfx/studio"
SCENE = "res://Studio/vfx_studio.tscn"
RECORDER = ROOT / ".agents/skills/vfx-authoring/scripts/record.sh"


def project_presets(project_key):
    project_dir = ROOT / PROJECTS[project_key][0]
    return {path.stem: path for path in sorted((project_dir / "Studio").glob("*.json"))}


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["preview", "check", "record"])
    parser.add_argument("presets", nargs="*", default=["standard"],
                        help="工程 Studio/*.json 的预设名或 JSON 路径；检查与录制可指定多个")
    parser.add_argument("--project", choices=sorted(PROJECTS),
                        help="选择 Studio 工程：core（BangDreamInSpire）或 content（ItsCrychic）")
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
    args = parser.parse_intermixed_args()
    if args.mode == "preview" and len(args.presets) > 1:
        parser.error("交互预览一次只打开一个预设")
    return args


def read_layout(path):
    if path.suffix != ".log":
        return json.loads(path.read_text())
    prefix = "[studio-layout] "
    capture = None
    with path.open(errors="replace") as log:
        for line in log:
            if prefix in line:
                capture = line.split(prefix, 1)[1]
    if capture is None:
        raise ValueError("日志中没有 vfxtest capture 记录")
    return json.loads(capture)


def resolve_preset(preset, args, layout, presets):
    path = presets.get(preset, Path(preset))
    config = json.loads(path.read_text())
    if layout is not None:
        for key in ("player", "enemies", "zoom", "offset"):
            config[key] = layout[key]
    if args.effect:
        config["timeline"] = [{"effect": args.effect}]
    if args.asset:
        config["timeline"] = [{"asset": args.asset.resolve()}]
    overrides = {
        "from": args.origin, "target": args.target, "layer": args.layer, "scale": args.scale,
        "sequence": args.sequence, "item": args.item, "hide": args.hide_node,
    }
    options = {key: value for key, value in overrides.items() if value is not None}
    if options or args.set:
        if len(config["timeline"]) != 1:
            raise ValueError("多事件预设请在 JSON 中指定各事件参数，或用 --effect 选择单个特效")
        event = config["timeline"][0]
        event.update(options)
        for pair in args.set:
            name, sep, raw = pair.partition("=")
            if not sep or not name:
                raise ValueError("--set 需要 参数=JSON值")
            event.setdefault("set", {})[name] = json.loads(raw)
    for event in config["timeline"]:
        if "asset" in event:
            event["clip"] = load_clip(event.pop("asset"), event.pop("sequence", None), event.pop("item", None))
        elif "sequence" in event or "item" in event:
            raise ValueError("序列与清单项仅适用于本地素材")
    if args.hide is not None:
        config["hide"] = args.hide.split(",") if args.hide else []
    if args.guides:
        config["guides"] = True
    if args.duration is not None:
        config["duration"] = args.duration
    duration = config.get("duration", 2.5)
    speed = config.get("speed", 1)
    if not (args.fps > 0 and duration > 0 and speed > 0 and math.isfinite(duration + speed)):
        raise ValueError("帧率、时长、速度须为正数")
    frames = math.ceil(duration * args.fps / speed)
    SCRATCH.mkdir(parents=True, exist_ok=True)
    run = Path(tempfile.mkdtemp(prefix=path.stem + "-", dir=SCRATCH))
    config["fixed_fps"] = 0 if args.mode == "preview" else args.fps
    if args.mode != "preview":
        config["loop"] = False
    resolved = run / "preset.json"
    resolved.write_text(json.dumps(config, ensure_ascii=False, indent=2, allow_nan=False) + "\n")
    return resolved, frames


def launch(args, godot, resolved, frames, project_dir):
    run = resolved.parent
    print(f"[studio] {project_dir.name} {resolved}", flush=True)
    if args.mode == "record":
        command = ["bash", RECORDER, "-s", SCENE, "--godot", godot, "-p", str(project_dir),
                   "-n", str(frames), "-f", str(args.fps), "-o", run / "studio.mp4", "--", resolved]
    else:
        command = [godot, "--path", str(project_dir), "--log-file", run / "godot.log"]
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


def select_project(args):
    if args.project:
        return args.project
    core = project_presets("core")
    content = project_presets("content")
    for preset in args.presets:
        if not Path(preset).exists() and preset in content and preset not in core:
            return "content"
    return "core"


def main():
    args = parse_args()
    project_key = select_project(args)
    project_dir = ROOT / PROJECTS[project_key][0]
    csproj = project_dir / PROJECTS[project_key][1]
    presets = project_presets(project_key)
    layout = read_layout(args.layout) if args.layout else None
    runs = [resolve_preset(preset, args, layout, presets) for preset in args.presets]
    if project_key == "content" and not (project_dir / "images").is_dir():
        raise SystemExit(
            "[studio] 内容工程缺少本体资源，请先运行：bash tools/sync-sts2-assets.sh ItsCrychic")
    output = subprocess.check_output(["dotnet", "msbuild", str(csproj),
                                      "-getProperty:GodotExe,Sts2DataDir"], text=True)
    props = json.loads(output)["Properties"]
    godot = props["GodotExe"]
    if not args.no_build:
        subprocess.run(["dotnet", "build", str(csproj), "-c", "Debug", "-v:q",
                        f"-p:Sts2Dir={ROOT / 'bin/BuildDeploy'}",
                        f"-p:Sts2DataDir={props['Sts2DataDir']}"], check=True)
    for resolved, frames in runs:
        launch(args, godot, resolved, frames, project_dir)


if __name__ == "__main__":
    try:
        main()
    except (OSError, LookupError, ValueError, TypeError, AttributeError, subprocess.CalledProcessError) as error:
        raise SystemExit(f"[studio] {error}") from None
