# 素材选择与本地交付

从动作句提取所需轮廓、方向、尺寸与峰值。先在本体、工程已有资源、程序化形状或 Shader 中寻找合适方案。需要外部素材时按实际可用性读取对应说明。

| 需求 | 入口 | 保存的身份 |
|---|---|---|
| 库存检索、版本化帧序列 | [Shiori](providers/shiori.md) | `asset_id`、`version_id`、序列名、帧键 |
| 恢复原有素材、迁移期检索 | [Polaris](providers/polaris.md) | UUID、名称、导出凭据 |
| 需要特定轮廓、纹理或手绘形状 | [生图](providers/image-generation.md) | 服务、模型、提示词、参考、可复现参数和原件 |
| 本体或工程资源 | 对应项目的 UID 和路径 | 路径、用途，外来原件另记哈希 |
| 程序化 | 生成脚本、Shader 或几何节点 | 实现路径、版本与参数 |

## 本地工作区

候选保存在 `.scratch/vfx/<effect>/assets/<candidate>/`。分别保存原件、来源凭据、处理后的派生文件以及适用的 `asset.json`。每次检索或生成使用独立目录，已有候选可离线重放。下载中断、哈希不符或帧表不完整时保留上个可用版本。优先用现有候选或几何草样继续验证运动和遮挡。交付时注明仍缺的指定素材。

单图将实际文件路径传给 `--asset`。多帧使用本地清单。以下为一张 128×64 双格图的字段示例，`blob_sha256` 填原件字节的 64 位十六进制 SHA-256。

```json
{
  "source": {"provider": "local"},
  "file_refs": [{"role": "primary", "name": "burst.png", "blob_sha256": "<原件 SHA-256>"}],
  "frame_map": {
    "mode": "grid",
    "frames": [
      {"key":"f00","rect":{"x":0,"y":0,"width":64,"height":64}},
      {"key":"f01","rect":{"x":64,"y":0,"width":64,"height":64}}
    ]
  },
  "sequences": [
    {"name":"default","frames":["f00","f01","f01"],"fps":12,"loop":false}
  ]
}
```

- 逐文件使用 `role` 与 `ordinal`（默认 0）配对，`name` 从清单所在目录解析。帧的 `source_file` 和 `source_file_ordinal` 默认取 `primary` 和 0。原件格式为 PNG、WebP 或 JPEG。动态图请提供显式帧表。
- `frame_map.frames` 按槽位列出唯一键。`grid` 与 `explicit` 需要原图像素矩形。`files` 可省略矩形取整张图。`single` 对应一帧静态图，可省略序列。
- `rotated` 表示顺时针旋转 90°，`source_size` 是未裁边画布宽高，`trim` 是内容在该画布中的矩形，`pivot` 是画布上的轴心坐标。Studio 依次使用帧轴心、序列轴心或画布中心。`empty: true` 指定透明槽。
- `sequences[].frames` 控制实际播放顺序，可重复、倒序或引用空槽。二选一填写 `fps`（大于 0 且不超过 1000）或逐帧 `frame_durations_ms`（与播放帧数相同，每项至少 1 ms）。`loop` 明确写布尔值。优先使用指定序列，其次为 `default_sequence`、名为 `default` 的序列、首条序列。
- `preset.json` 保存解析后的素材信息和本地相对路径。重放会重新校验所引用原件的哈希。只在原件和清单齐备时复用。更换候选后从源清单重新启动。

## 目视与采用

1. 用联络表验证形状，接近原始尺寸观察主体边缘、中心孔洞、异色描边和透明通道。对照预计显示尺寸，放大超过 3 倍重点检查插值模糊。带色素材乘算染色可能发暗，黑底素材用代表性背景测试混合。
2. 需要看染色与叠放时用[静态预演](preview-spec.md)。在 [Studio](../../../../docs/vfx-studio.md) 核对实际尺寸、帧序、首尾、命中点和 UI 的遮挡。原图与 Shader 实装分别验证。
3. 对拟复制的文件运行 `python3 .agents/skills/vfx-authoring/scripts/check_asset_origin.py <文件或目录>`。按[开发指南第 4 节](../../../../docs/vfx-authoring.md) 处理 BODY、LOCAL、REVIEW 和正式来源记录。
