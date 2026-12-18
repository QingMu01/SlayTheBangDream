# Polaris 迁移期选材

需要恢复旧 UUID 或从现有库挑选候选时，按会话公开的工具与参数操作。读取元数据和导出候选即可。库内改名、打标签和修订描述属于独立任务。选定后回到[通用素材流程](../asset-selection.md)。

## 工具序列

```
library_info                  # 首次连接：库规模、已有标签、覆盖率
  ↓
search_assets                 # 结构化过滤定位候选（纯文本，最省 token）
  ↓                           #   preview="contact_sheet" 可在同一响应带出本页联络表，省一轮调用
render_contact_sheet          # 批量目视（≤256 个，cell_size 128–256）★关键步骤
  ↓
get_assets                    # 同批 uuid 批量读文本 + features（≤64 个）
  ↓
render_asset_preview          # 只对少数候选看高清（默认 1024）
  ↓
get_asset_group_preview       # 图集/序列帧：拿帧结构（行列数与帧尺寸）
  ↓
export_assets                 # 导出到 .scratch/vfx/（绝对路径，自动创建目录）
```

**`candidate_set_id` 优先于手抄 uuid 列表**：每次 `search_assets` 都会返回它（0 命中省略），
`render_contact_sheet` / `get_assets` / `export_assets` 可直接传入，保证同一批有序候选——
编号与内联预览徽标、`export_assets` 的 `selected` 位置号是同一套。它是**会话内快照**
（TTL 600 s，进程重启即失效），条目元数据变过会进 `stale_items[]` 回显，不要跨会话复用，
也不要把它当成库内持久身份（溯源仍靠 uuid）。

## `search_assets` 的结构化过滤（比关键词强得多）

全部是 SQL 级过滤，`total` 即真实命中数。VFX 选材常用的：

| 参数 | 用途 |
|---|---|
| `tags:["VFX"]` | 定位特效素材大类 |
| `alpha` | 透明占比区间。`[0.5,1.0]` 找大面积透明贴图 |
| `fill_ratio` | 剪影填充率。环形/框线偏低，实心接近 1 |
| **`holes`** | **剪影洞数区间。`[0,0]` = 只要实心的**——找爆散/光斑/闪光核心时必加，能直接排除"中心是黑洞"的素材 |
| **`components`** | **剪影连通数区间。`[1,1]` = 只要单颗主体**——直接排除散点图集，比看名字可靠 |
| `glow_range` / `glow` | 辉光强度区间 / 布尔 |
| `brightness` | 内容区平均亮度 |
| `edge_softness` | 边缘柔硬。`[0,0.1]` 找硬边贴纸（仅带 alpha 的素材有值） |
| `dark_outline` | 深色描边占比。**染色前用 `[0,0]` 排除自带描边的**（描边会残留异色） |
| `layout` | 构图：`centered` / `full` / `horizontal` / `vertical` |
| `colors` + `color_min_ratio` | 主色过滤 + 最低占比。**要找能染色的素材就用 `colors:["白"]` + `color_min_ratio:0.9`** |
| `kinds` / `sub_types` | `image` / `asset_group`；`grid_atlas` / `image_sequence` / `atlas` |
| `width` / `height` | 像素尺寸区间。放大超过 3× 时按实际显示尺寸检查插值模糊 |

AI 元数据硬过滤（接受英文 id / 中文标签 / 别名；字段内 OR、字段间 AND）：

| 参数 | 用途 |
|---|---|
| **`atlas_mode`** | 图集语义：`animation_sequence`（顺序播放帧）/ `static_variants`（**静态变体，不是播放帧**）。比靠连通数猜图集可靠 |
| `texture_kind` | 纹理类型：`noise` / `halftone`——找噪声、网点纹理时直接用 |
| **`text_presence`** | 文字类型（如罗马数字）。**贴图进特效前排除带字素材**，否则文字会被一起染色、放大穿帮 |
| `motion` | 动作过滤（如 flap）；配合 `loop` 区分循环 / 单次 |
| `field_status` | 字段级新鲜度，每项 `field:status`（如 `motion:uncertain`），多条件 AND。主要服务标注排产，选材主线一般不用 |

**stale（过期）元数据既不参与上述值型过滤，也不进检索文本**——所以「按元数据搜不到」
不等于「库里没有」，可能只是标注过期或尚未标注。怀疑这种情况时退回不依赖 AI 元数据的
特征过滤（`alpha` / `holes` / `components` / `fill_ratio` 等）再目视。

**一次到位的常用组合**（找"干净、可染色、实心的单颗星芒"）：

```
tags: ["VFX"], kinds: ["image"],
colors: ["白"], color_min_ratio: 0.9,
holes: [0, 0], dark_outline: [0, 0],
width: [128, 2048]
```

**只有 `query` 文本的多词 AND 无命中时才自动放宽为 OR**，并在 `relaxed` 字段说明——看到 `relaxed`
就说明文本条件是"或"的关系，别误判。**结构化过滤条件之间不会互相放宽**：不可匹配的条件就是 0 命中，
非法取值报 `invalid_params`。主体级选材另有独立的 `widen`（默认 `auto`）：`mode=strict` 且严格档
命中 < 5 条时自动追加一次放宽档，**只放宽角色默认过滤与 facet 的 AND→OR，显式约束不动**；
逐条候选看 `match_via = strict|widened`，诊断在 `effective_constraints.widened`。

**关键词检索现在也会命中 AI 元数据词元**（FTS v3：`name` 权重 10 > `metadata` 9 > `semantics` 5，
旧七字段描述已并入 `semantics`）。查询词正好是受控词元（id / 中文标签 / 别名，单 token）时，
带该词元的资产会排在"描述里顺带提到"的前面——只改排序、不过滤。结构化过滤仍是硬约束，
关键词适合探方向，不适合当排除依据。

## 特征字段解读（`get_asset` / `get_assets` 的 `features`）

> **先读规范再选材**：`get_selection_spec`（或 resource `polaris://spec/selection[.json]`）
> 是受控取值与阈值的权威来源，由 Polaris 核心注册表生成。
> 与预演脚本的口径对照见 [selection-contract.md](../selection-contract.md)。

| 字段 | 怎么读 |
|---|---|
| **剪影连通数** | **1 = 单颗；多 = 散点或图集** ← 最容易看错的一栏 |
| 剪影填充率 | 低（<0.3）= 细芒 / 星形；高（>0.7）= 实心光斑 |
| 透明占比 / alpha 状态 | 看「透明占比」数值 + `alpha_has_non_opaque`：**有没有 alpha 由布尔量决定**，别用透明占比的百分比反推（v4 起口径明确） |
| 辉光 | 档位直接决定能不能当"发光核心"层 |
| 亮度 | 与辉光一起决定明度档位 |
| **主体框 / 对象** | 看「背景」与掩码方法（v4 起的口径，当前特征版本以 spec 的 `versions.featuresVersion` 为准）：有 alpha → 按 alpha 事实取内容框；**识别到贴边均匀背景（黑底/白底）→ 剔除背景后取内容框，框会收紧**；只有在「未识别到背景、整幅即主体」时框才等于满幅，此时尺寸结论不可用于缩放。黑底素材**不是**不可用 |
| **洞数** | 优先检查圆环、框线和主体中心的透明区域，按设计意图判断 |
| **中心孔** | 单独一栏（experimental）：只有"洞的质心落在主体框中心区 + 覆盖中心像素 + 面积达标"才算中心孔，**不能用任意孔洞替代** |
| **深色描边** | `> 0` 表示自带描边。染成单色时描边会残留异色（如金边在冷色下变黄边）；黑底加法贴图不判此项（边缘发暗是衰减而非描边，会显示"不适用"） |
| **逐维度状态** | `known` / `missing` / `not_applicable` / `stale` / `failed`：**「不适用」与「没测出来」含义不同**，后两者都不能当作通过 |

## 判定决策树

```
alpha 状态：alpha_has_non_opaque ?
├─ 是 → 有 alpha
│   ├─ 连通数 = 1 → 单颗 → 粒子贴图 / 单个 Sprite2D
│   ├─ 连通数多   → 检查是否为散点、静态变体或序列图集
│   └─ 亮度恒为 1 → 必须 alpha_add，禁止压黑
└─ 否（不透明）
    ├─ 识别到黑底 → 仍可用：crush_add；black_point/softness 按该素材实测，不固定套阈值
    │                 主体框已剔除背景（不要再用"满幅"推断尺寸）
    ├─ 连通数 = 1 → 单颗光形 → 同样按实测压黑参数
    └─ 连通数多   → 若为序列图集，用 get_asset_group_preview 核对帧结构
```

## 核对与导出

- 缩略图可能掩盖中心空洞、细描边和小型重复图案。按接近原始分辨率查看主体，核对形状、亮色区域和边缘。遇到整批误标可用 `list_import_batches` 定位批次，再比对联络表和详情。
- 深色背景会降低 dHash 的辨识力。近似检索结果逐张核对，乘算染色优先检查白色或中性灰阶候选。按需参考[特征阈值](../selection-contract.md)。
- 导出目录使用 `.scratch/vfx/<effect>/assets/<candidate>/` 的绝对路径，每次选新目录。核对各项导出结果，保留导出的 `_provenance.json`、原始 UUID、名称、文件哈希与网格参数。失败项单独重试，避免混入旧文件。
- 单图可直接在 Studio 预览。多帧按返回的帧结构整理本地清单，用 `source.provider = "polaris"` 和 `source.uuid` 记录原始身份。演出自行决定的播放时长、方向或停留应在计划中注明。
