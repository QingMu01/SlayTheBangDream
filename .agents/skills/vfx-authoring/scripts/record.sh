#!/usr/bin/env bash
#
# record.sh —— 录帧核对：把特效场景渲染成 PNG 序列并合成 mp4 / gif。
#
# 录制单场景或 VFX Studio 舞台，供原速观看和逐帧核对。
# 本脚本刻意【不】使用 --headless：headless 无渲染，录不到画面。
#
# 用法：
#   bash .agents/skills/vfx-authoring/scripts/record.sh -s "res://BangDreamInSpire/scenes/vfx/staff_ring_vfx.tscn"
#   bash .agents/skills/vfx-authoring/scripts/record.sh -s "<场景>" -n 130 -c "760:760:580:160" --gif
#
# 选项：
#   -s, --scene   场景 res:// 路径（必填）
#   -p, --project-dir  Godot 工程目录，默认核心工程 BangDreamInSpire
#   -n, --frames  帧数，默认 130
#   -f, --fps     帧率，默认 60
#   -o, --out     输出 mp4 路径，默认 .scratch/vfx/out/<场景名>.mp4
#   -c, --crop    ffmpeg crop 参数，如 "760:760:580:160"
#       --gif     额外合成 gif
#       --godot   Godot 可执行文件路径，默认通过 MSBuild 解析
#       --        将后续参数作为 Godot 场景参数传入
#       --encoder 视频编码器；默认按 libx264 → libopenh264 → mpeg4 挑第一个可用的
#
set -euo pipefail

SCENE=""
FRAMES=130
FPS=60
OUT=""
CROP=""
GIF=0
GODOT="${GODOT:-}"
PROJECT_DIR=""
ENCODER=""
SCENE_ARGS=()

while (($#)); do
    case "$1" in
        -s|--scene)  SCENE="${2:?--scene 需要一个参数}"; shift 2 ;;
        -p|--project-dir) PROJECT_DIR="${2:?--project-dir 需要一个目录参数}"; shift 2 ;;
        -n|--frames) FRAMES="${2:?}"; shift 2 ;;
        -f|--fps)    FPS="${2:?}"; shift 2 ;;
        -o|--out)    OUT="${2:?}"; shift 2 ;;
        -c|--crop)   CROP="${2:?}"; shift 2 ;;
        --) shift; SCENE_ARGS=("--" "$@"); break ;;
        --gif)       GIF=1; shift ;;
        --godot)     GODOT="${2:?}"; shift 2 ;;
        --encoder)   ENCODER="${2:?}"; shift 2 ;;
        -h|--help)   sed -n '2,21p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "未知选项：$1" >&2; exit 2 ;;
    esac
done

die() { printf '错误：%s\n' "$*" >&2; exit 1; }
[[ -n "$SCENE" ]] || die "必须指定 -s/--scene"

REPO="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../../../.." && pwd)"
[[ -n "$PROJECT_DIR" ]] || PROJECT_DIR="$REPO/BangDreamInSpire"
[[ -d "$PROJECT_DIR" ]] || die "找不到工程目录：$PROJECT_DIR"
CSPROJ="$(find "$PROJECT_DIR" -maxdepth 1 -name '*.csproj' 2>/dev/null | head -n1)"
[[ -n "$CSPROJ" ]] || die "工程目录里找不到 .csproj：$PROJECT_DIR"

# 带条件的 GodotExe 和本机覆盖需要由 MSBuild 求值。
if [[ -z "$GODOT" ]] && command -v dotnet >/dev/null 2>&1; then
    GODOT="$(dotnet msbuild "$CSPROJ" -getProperty:GodotExe)" || GODOT=""
fi
if [[ -z "$GODOT" ]]; then
    GODOT="${GODOT_EXE:-$(command -v godot || true)}"
fi
[[ -n "$GODOT" && -x "$GODOT" ]] || die "找不到 Godot，请用 --godot 指定或检查项目的 GodotExe"

SLUG="$(basename "$SCENE" .tscn)"
STAMP="$(date +%Y%m%d-%H%M%S)"
mkdir -p "$REPO/.scratch/vfx/rec"
REC="$(mktemp -d "$REPO/.scratch/vfx/rec/$SLUG-$STAMP-XXXXXX")"

echo "[record] 工程   $PROJECT_DIR"
echo "[record] 场景   $SCENE"
echo "[record] 帧数   $FRAMES @ $FPS fps（约 $(awk "BEGIN{printf \"%.3f\", $FRAMES/$FPS}") 秒）"
echo "[record] Godot  $GODOT"
echo "[record] 输出   $REC"

# 注意：--write-movie 与 --headless 不能同时使用。
# --log-file 指向工作区，绕开受限环境写不了 Godot 日志目录的失败。
set +e
"$GODOT" \
    --path "$PROJECT_DIR" \
    --write-movie "$REC/frame.png" \
    --fixed-fps "$FPS" \
    --quit-after "$FRAMES" \
    --log-file "$REC/godot.log" \
    "$SCENE" "${SCENE_ARGS[@]}"
GODOT_EXIT=$?
set -e

FRAME_COUNT=$(find "$REC" -maxdepth 1 -name 'frame*.png' | wc -l)
echo "[record] Godot 退出码 $GODOT_EXIT，产出 $FRAME_COUNT 帧"

if [[ "$SCENE" == "res://Studio/vfx_studio.tscn" ]]; then
    if ((GODOT_EXIT != 0 || FRAME_COUNT != FRAMES)) || ! grep -Fq '[studio] ready' "$REC/godot.log"; then
        die "舞台未就绪或帧数不足，详见 $REC/godot.log"
    fi
    # 窗口停止绘制时 Movie Maker 可能用末帧填满输出目录。
    RENDERED=$(awk '/^[0-9]+ frames at [0-9]+ FPS/ { print $1 }' "$REC/godot.log")
    if [[ -n "$RENDERED" && "$RENDERED" != "$FRAMES" ]]; then
        die "引擎实际绘制了 $RENDERED/$FRAMES 帧，请保持录制窗口可见并重试"
    fi
    if awk '/ERROR:/ && !/Error opening file .res:\/\/icon\.svg./ { failed=1 } END { exit !failed }' "$REC/godot.log"; then
        die "舞台渲染出错，详见 $REC/godot.log"
    fi
fi
if ((FRAME_COUNT == 0)); then
    echo "[record] 没有产出任何帧。检查 $REC/godot.log" >&2
    [[ -f "$REC/godot.log" ]] && tail -n 40 "$REC/godot.log" >&2 || true
    exit 1
fi
if ((FRAME_COUNT != FRAMES)); then
    echo "[record] 警告：帧数 $FRAME_COUNT 与请求的 $FRAMES 不一致（场景可能提前自毁或退出）" >&2
fi

command -v ffmpeg >/dev/null || die "PATH 里找不到 ffmpeg"

# 挑一个真实存在的视频编码器：libx264 最通用，但部分发行版（如 Fedora 的 ffmpeg）不打包它
pick_encoder() {
    local e
    for e in ${1:-libx264 libopenh264 mpeg4}; do
        if ffmpeg -hide_banner -encoders 2>/dev/null | awk -v e="$e" '$2 == e { found = 1 } END { exit !found }'; then
            printf '%s' "$e"
            return 0
        fi
    done
    return 1
}
ENC="$(pick_encoder "$ENCODER")" || die "ffmpeg 里找不到可用的 H.264 编码器（可用 --encoder 指定）"
case "$ENC" in
    libx264)     VOPTS=(-crf 18) ;;
    libopenh264) VOPTS=(-b:v 20M) ;;
    mpeg4)       VOPTS=(-qscale:v 3) ;;
    *)           VOPTS=() ;;
esac

mkdir -p "$REPO/.scratch/vfx/out"
[[ -n "$OUT" ]] || OUT="$REPO/.scratch/vfx/out/$SLUG.mp4"

ENCODE=(-y -loglevel error -framerate "$FPS" -i "$REC/frame%08d.png")
if [[ -n "$CROP" ]]; then
    ENCODE+=(-vf "crop=$CROP")
fi
ENCODE+=(-c:v "$ENC" "${VOPTS[@]}" -pix_fmt yuv420p "$OUT")
ffmpeg "${ENCODE[@]}" || die "ffmpeg 合成 mp4 失败"
echo "[record] mp4    $OUT（编码器 $ENC）"

if ((GIF)); then
    GIF_PATH="${OUT%.*}.gif"
    PALETTE="$REC/palette.png"
    CHAIN="fps=30,scale=720:-1:flags=lanczos"
    ffmpeg -y -loglevel error -framerate "$FPS" -i "$REC/frame%08d.png" \
        -vf "$CHAIN,palettegen" "$PALETTE"
    ffmpeg -y -loglevel error -framerate "$FPS" -i "$REC/frame%08d.png" -i "$PALETTE" \
        -lavfi "$CHAIN[x];[x][1:v]paletteuse" "$GIF_PATH"
    echo "[record] gif    $GIF_PATH"
fi

if [[ "$SCENE" == "res://Studio/vfx_studio.tscn" ]]; then
    exit 0
fi
echo ""
echo "[record] 下一步：抽帧目视 + 机器校验"
echo "  python .agents/skills/vfx-authoring/scripts/verify_frames.py \"$REC\" --fps $FPS"
