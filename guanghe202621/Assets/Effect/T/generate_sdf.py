"""
SDF (Signed Distance Field) 距离图生成脚本
根据 PNG 图片的 Alpha 通道自动生成 SDF 灰度图。

规则：
  - 轮廓边缘 = 50% 灰 (128)
  - 物体内部 -> 黑色 (0)
  - 物体外部 -> 白色 (255)
  - 距离范围由 max_distance 控制（像素单位）
  - 仅根据 Alpha 判断形状，不考虑颜色

用法：
  python generate_sdf.py <输入图片路径> [输出路径] [--maxdist N] [--padding N]
  python generate_sdf.py --folder <文件夹路径> [--suffix _OutlineSDF] [--maxdist N] [--padding N]
"""

import argparse
import os
import sys
import numpy as np
from PIL import Image
from scipy.ndimage import distance_transform_edt


def generate_sdf(input_path, output_path=None, max_distance=96, padding=0):
    """
    从 PNG 图片的 Alpha 通道生成 SDF 距离图。

    Args:
        input_path: 输入 PNG 路径
        output_path: 输出 PNG 路径，None 则自动生成
        max_distance: 最大距离范围（像素），对应白到黑的渐变范围
        padding: 额外添加的边距（像素），为大尺寸描边预留空间

    Returns:
        输出文件路径
    """
    img = Image.open(input_path).convert("RGBA")
    alpha = np.array(img.split()[-1], dtype=np.float32) / 255.0

    h, w = alpha.shape

    # 如果需要 padding，扩展画布
    if padding > 0:
        padded = np.zeros((h + padding * 2, w + padding * 2), dtype=np.float32)
        padded[padding:padding + h, padding:padding + w] = alpha
        alpha = padded

    # 二值化：alpha > 0.5 视为内部
    inside = alpha > 0.5

    # 计算到边缘的距离（内部和外部分别算）
    # 外部距离：从每个外部像素到最近内部像素的距离
    dist_outside = distance_transform_edt(~inside)
    # 内部距离：从每个内部像素到最近外部像素的距离
    dist_inside = distance_transform_edt(inside)

    # 组合成有符号距离：内部为负，外部为正
    # 边缘（alpha ~ 0.5）处距离为 0
    signed_dist = dist_outside.astype(np.float32) - dist_inside.astype(np.float32)

    # 映射到 0~255 灰度值
    # 距离 = -max_distance  -> 0 (黑，内部深处)
    # 距离 = 0              -> 128 (中灰，轮廓)
    # 距离 = +max_distance  -> 255 (白，外部远处)
    normalized = (signed_dist / max_distance + 1.0) * 0.5
    normalized = np.clip(normalized, 0.0, 1.0)

    sdf = (normalized * 255.0).astype(np.uint8)

    # 保存为灰度 PNG
    out_img = Image.fromarray(sdf, mode="L")

    if output_path is None:
        base, ext = os.path.splitext(input_path)
        output_path = base + "_OutlineSDF.png"

    out_img.save(output_path, "PNG")
    print(f"  生成: {output_path}  ({sdf.shape[1]}x{sdf.shape[0]}, max_dist={max_distance}px)")
    return output_path


def process_folder(folder, suffix="_OutlineSDF", max_distance=96, padding=0):
    """批量处理文件夹中的所有 PNG（跳过已经是 SDF 的图）"""
    count = 0
    for fname in sorted(os.listdir(folder)):
        if not fname.lower().endswith(".png"):
            continue
        # 跳过已经是 SDF 的图
        if suffix.lower() in fname.lower():
            continue
        # 跳过 OutlinePadded 等辅助图
        if "OutlinePadded" in fname:
            continue

        input_path = os.path.join(folder, fname)
        base, _ = os.path.splitext(fname)
        output_path = os.path.join(folder, base + suffix + ".png")

        print(f"处理: {fname}")
        try:
            generate_sdf(input_path, output_path, max_distance=max_distance, padding=padding)
            count += 1
        except Exception as e:
            print(f"  失败: {e}")

    print(f"\n完成！共生成 {count} 张 SDF 图。")


def main():
    parser = argparse.ArgumentParser(description="从 PNG Alpha 生成 SDF 距离图")
    parser.add_argument("input", nargs="?", help="输入图片路径，或 --folder 指定文件夹")
    parser.add_argument("output", nargs="?", default=None, help="输出图片路径（可选）")
    parser.add_argument("--folder", help="批量处理指定文件夹中的所有 PNG")
    parser.add_argument("--maxdist", type=int, default=96, help="最大距离范围（像素），默认 96")
    parser.add_argument("--padding", type=int, default=0, help="额外边距（像素），默认 0")
    parser.add_argument("--suffix", default="_OutlineSDF", help="批量输出文件名后缀，默认 _OutlineSDF")

    args = parser.parse_args()

    if args.folder:
        process_folder(args.folder, suffix=args.suffix, max_distance=args.maxdist, padding=args.padding)
    elif args.input:
        generate_sdf(args.input, args.output, max_distance=args.maxdist, padding=args.padding)
    else:
        parser.print_help()
        sys.exit(1)


if __name__ == "__main__":
    main()
