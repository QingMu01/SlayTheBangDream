# Shiori 版本与候选

操作前查看当前会话公开的只读工具和字段。需要核对契约时查 Shiori 仓库 `docs/DESIGN.md`、`docs/contracts/mcp.md` 和 `docs/contracts/core-api.md` 中的 FrameMap、Sequence 与 ExportManifest。

1. 用 `list_facets` 看筛选字段和覆盖情况，`search_assets` 找候选。结果数量受索引覆盖和权限影响。优先按实际画面与动作筛选。
2. `get_assets` 固定资产和具体版本，将成功项的 `structuredContent.items[i].asset.version` 保存为 `asset.json`。也可以保存整个 `asset` 对象。保留完整 `file_refs`、`frame_map.frames`、`sequences` 与默认序列。用 `get_previews` 核对帧条、联络表或槽位叠图。预览编号从 1 开始，槽索引从 0 开始，引用使用帧键和序列名。截断的预览清单只用于目视。
3. 对每个需要的 `file_refs` 文件，将 `role` 作为 `file_role`，连同对应的 `ordinal`（默认 0）、`asset_id`、`version_id` 调用 `read_content`。完整图片可从无损 image 块取原件，分块读取按 `offset` 和 `bytes_returned` 拼接解码后的 `data_base64`，核对总长度与文件 SHA-256。客户端只能取得展示图时，改用可取得原件的导出入口或其他候选。
4. 保存原件到清单目录，核对各项 `name` 与文件路径。需要消除文件重名时，在本地副本调整 `name` 并保留原始版本响应。用 `--asset <asset.json> --sequence <序列名>` 检查。后台任务仅在有任务 ID 时用 `get_job` 查看。
5. 受控导出可用后，优先使用提供原件的 `shiori-export-manifest-v1`。在服务授权的输出根导出，将整份清单和文件按原相对路径放入工作区。批量清单加 `--item 0` 等下标。适配器按角色、序号、长度和哈希匹配直接复制的原件。仅有转换后帧图的清单需另取原件，源图坐标只适用于对应原件。

同一张 4×2 图集可以有 8 个槽、7 个有效图形。序列 A 播前七格后结束，B 再停留一格透明帧，C 让前七格重复。三者的源文件哈希可以完全相同。保留版本、序列、帧键与时长，连同最终文件摘要写入[项目记录](../../../../../docs/mechanic-authoring.md)。

预览 ID、会话 URI、服务地址和令牌均属于临时访问上下文。舞台仅从[本地工作区](../asset-selection.md)读取文件。
