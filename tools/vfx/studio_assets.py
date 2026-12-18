"""把工作区原图或已冻结的版本清单转换为 Studio 播放数据。"""
import hashlib
import json
import math
from pathlib import Path

ASSETS = Path(__file__).resolve().parents[2] / ".scratch/vfx"


def checked_path(base, name):
    path = (base / name).resolve(strict=True)
    if not path.is_relative_to(base.resolve()) or not path.is_file():
        raise ValueError(f"候选文件需位于 {base} 内，收到 {name}")
    return path


def identity(ref):
    return ref["role"], ref.get("ordinal", 0)


def exported_version(manifest, item):
    """只用能逐字节对应版本原件的输出解释源图坐标。"""
    if manifest["schema"] != "shiori-export-manifest-v1":
        raise ValueError(f"未知导出清单格式 {manifest['schema']}")
    if item is None and len(manifest["items"]) != 1:
        raise ValueError("批量导出清单需用 --item 选择一项")
    index = item if item is not None else 0
    if not 0 <= index < len(manifest["items"]):
        raise ValueError("导出清单项越界")
    entry = manifest["items"][index]
    originals = {identity(ref): ref for ref in entry["source_files"]}
    files = []
    for output in entry["outputs"]:
        if "source_file" not in output or "frame_key" in output:
            continue
        ref = originals[identity(output["source_file"])]
        if output["sha256"] == ref["blob_sha256"] and output["size_bytes"] == ref["size_bytes"]:
            files.append({**ref, "name": output["path"]})
    return {**entry["source"], "file_refs": files, "frame_map": entry["frame_map"],
            "sequences": entry["sequences"]}


def load_version(path, item):
    data = json.loads(path.read_text())
    if "schema" in data:
        return exported_version(data, item)
    if item is not None:
        raise ValueError("--item 仅用于 Shiori 导出清单")
    return data.get("version", data)


def timing(version, name, frames):
    sequences = version.get("sequences", [])
    if not sequences:
        if name or len(frames) != 1 or version["frame_map"]["mode"] != "single":
            raise ValueError("缺少播放序列，仅 single 单图可以省略")
        return {"order": list(frames), "durations": [], "loop": False}
    selected = name or version.get("default_sequence")
    if not selected:
        selected = "default" if any(s["name"] == "default" for s in sequences) else sequences[0]["name"]
    matches = [s for s in sequences if s["name"] == selected]
    if not selected or len(matches) != 1:
        raise ValueError(f"序列不存在或重名 {selected}")
    sequence = matches[0]
    order = sequence["frames"]
    if not isinstance(order, list) or not order or any(key not in frames for key in order):
        raise ValueError(f"序列为空或引用了未知帧 {selected}")
    fps = sequence.get("fps")
    durations = sequence.get("frame_durations_ms")
    if (fps is None) == (durations is None):
        raise ValueError("序列需要且只能指定 fps 或 frame_durations_ms")
    if fps is not None:
        if type(fps) not in (int, float) or not 0 < fps <= 1000:
            raise ValueError("fps 必须在 (0,1000] 内")
        durations = [1000 / fps] * len(order)
    if len(durations) != len(order) or any(d < 1 or not math.isfinite(d) for d in durations):
        raise ValueError("逐帧时长须至少为 1 ms 且与序列等长")
    if type(sequence["loop"]) is not bool:
        raise ValueError("loop 需要布尔值")
    return {"sequence": selected, "order": order, "durations": durations,
            "loop": sequence["loop"], "pivot": sequence.get("pivot")}


def load_clip(filename, sequence=None, item=None):
    path = checked_path(ASSETS, filename)
    if path.suffix.lower() != ".json":
        if sequence is not None or item is not None:
            raise ValueError("单图无序列或清单项")
        version = {"file_refs": [{"role": "primary", "name": path.name,
                                  "blob_sha256": hashlib.sha256(path.read_bytes()).hexdigest()}],
                   "frame_map": {"mode": "single", "frames": [{"key": "f00"}]}}
    else:
        version = load_version(path, item)
    source = version.get("source", {"provider": "local"})
    if "asset_id" in version or "version_id" in version:
        source = {"provider": "shiori", "asset_id": version["asset_id"], "version_id": version["version_id"]}
    if source["provider"] == "shiori" and not (source.get("asset_id") and source.get("version_id")):
        raise ValueError("Shiori 候选需要 asset_id 与 version_id")
    if source["provider"] == "polaris" and not source.get("uuid"):
        raise ValueError("Polaris 候选需要 uuid")

    files = {}
    for ref in version["file_refs"]:
        key = identity(ref)
        if key in files:
            raise ValueError(f"文件身份重复 {key}")
        files[key] = ref
    sources = {}
    images = {}
    frames = {}
    for slot in version["frame_map"]["frames"]:
        key = slot["key"]
        if not key.strip() or key in frames:
            raise ValueError(f"帧键为空或重复 {key}")
        ref = slot.get("source_file", "primary"), slot.get("source_file_ordinal", 0)
        if ref not in files:
            raise ValueError(f"{key} 缺少原件 {ref}")
        if ref not in sources:
            info = files[ref]
            image = checked_path(path.parent, info["name"])
            location = image.relative_to(ASSETS.resolve()).as_posix()
            digest = info["blob_sha256"]
            if location in images and images[location]["sha256"] != digest:
                raise ValueError(f"同一路径对应不同的文件哈希 {location}")
            images[location] = {"path": location, "sha256": digest}
            sources[ref] = location
        rect = slot.get("rect", slot.get("source_rect"))
        if rect is None and version["frame_map"]["mode"] not in ("files", "single"):
            raise ValueError(f"{key} 缺少原件矩形")
        frames[key] = {"file": sources[ref], "rect": rect, "empty": slot.get("empty", False),
                       "rotated": slot.get("rotated", False), "trim": slot.get("trim"),
                       "size": slot.get("source_size", slot.get("display_size")), "pivot": slot.get("pivot")}
    return {"source": source, "files": list(images.values()), "frames": frames,
            **timing(version, sequence, frames)}
