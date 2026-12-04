"""把准备好的程序目录打包成带向导的自解压安装程序。

用法（普通 Python 3.8 及以上）：
    python build_installer.py --payload path\\to\\payload --out dist

步骤：
  1. 读取 installer.config.json（或 --config 指定的文件），取出产品名和版本；
  2. 编译 Installer/A11ySetup.csproj，把配置作为资源嵌进 exe（也可以 --setup-exe 用现成的）；
  3. 把 payload 目录压缩成 zip，并写入 setup-info.txt（product=、version=）；
  4. 把 zip 拼到安装程序末尾：8 字节小端偏移 + 标记 A11YSET1；
  5. 写出后缀为 .sha256 的校验文件。

Payload 目录里放什么由你决定：安装程序会原样解压到用户选择的安装目录。
app 主程序、help 文档、诊断脚本等路径要和配置里的 appExe、shortcuts、diagnostics 对得上。
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
PROJECT = HERE / "Installer" / "A11ySetup.csproj"
MAGIC = b"A11YSET1"
TRAILER = struct.Struct("<q8s")

INVALID_FILENAME = re.compile(r'[<>:"/\\|?*\x00-\x1f]')


def fail(message):
    print("错误：" + message, file=sys.stderr)
    raise SystemExit(1)


def safe_filename(text, fallback="installer"):
    """把产品名和版本变成 Windows 可用的文件名片段。"""
    cleaned = INVALID_FILENAME.sub("_", str(text)).strip().strip(".")
    return cleaned or fallback


def load_config(path):
    try:
        with open(path, encoding="utf-8-sig") as f:
            data = json.load(f)
    except OSError as exc:
        fail(f"读不到配置文件 {path}：{exc}")
    except json.JSONDecodeError as exc:
        fail(f"配置文件不是合法 JSON：{path}:{exc.lineno}:{exc.colno} {exc.msg}")
    if not isinstance(data, dict):
        fail("配置文件顶层必须是 JSON 对象。")
    return data


def validate_config(config):
    product = config.get("product")
    if not isinstance(product, dict):
        fail("配置缺少 product 对象。")
    product_id = str(product.get("id") or "").strip()
    name = str(product.get("name") or "").strip()
    if not product_id:
        fail("配置缺少 product.id。")
    if not re.fullmatch(r"[A-Za-z0-9_-]+", product_id):
        fail("product.id 只能包含 ASCII 字母、数字、连字符和下划线；它会进入注册表键和安装包校验。")
    if not name:
        fail("配置缺少 product.name。")
    app_exe = str(product.get("appExe") or "").strip()
    if not app_exe:
        fail("配置缺少 product.appExe。")
    version = str(product.get("version") or "").strip()
    return product_id, name, app_exe, version


def build_setup(config_path, stage, extra_props):
    if shutil.which("dotnet") is None:
        fail("找不到 dotnet。请安装 .NET SDK，或用 --setup-exe 指定已编译好的 A11ySetup.exe。")
    if not PROJECT.exists():
        fail(f"找不到项目文件：{PROJECT}")

    out_dir = stage / "setup"
    out_dir.mkdir(parents=True, exist_ok=True)
    cmd = [
        "dotnet", "build", str(PROJECT),
        "-c", "Release",
        "-v", "minimal",
        "-nologo",
        f"-p:InstallerConfigFile={Path(config_path).resolve()}",
        f"-p:OutputPath={str(out_dir) + os.sep}",
        "-p:AppendTargetFrameworkToOutputPath=false",
    ]
    for prop in extra_props:
        cmd.append("-p:" + prop)
    print("» " + " ".join(cmd), flush=True)
    try:
        subprocess.run(cmd, check=True, cwd=HERE)
    except subprocess.CalledProcessError as exc:
        fail(
            "编译安装程序失败（退出码 %d）。常见原因：本机没有 .NET Framework 4.8 "
            "开发包/参考程序集，或没有 .NET SDK。详见 README 的“构建”。" % exc.returncode
        )

    exe = out_dir / "A11ySetup.exe"
    if not exe.exists():
        found = list(out_dir.rglob("A11ySetup.exe"))
        if not found:
            fail(f"编译完成但找不到 A11ySetup.exe：{out_dir}")
        exe = found[0]
    return exe


def check_no_payload(setup_exe):
    with open(setup_exe, "rb") as f:
        f.seek(0, os.SEEK_END)
        size = f.tell()
        if size < 16:
            return
        f.seek(-16, os.SEEK_END)
        tail = f.read(16)
    if tail[8:] == MAGIC:
        fail("指定的安装程序末尾已经带有压缩包，不能重复拼接。请用未打包的 A11ySetup.exe。")


def make_payload_zip(payload_dir, zip_path, product_id, version):
    if not payload_dir.is_dir():
        fail(f"payload 目录不存在：{payload_dir}")

    files = sorted(p for p in payload_dir.rglob("*") if p.is_file())
    if not files:
        fail(f"payload 目录是空的：{payload_dir}")

    skipped = 0
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        z.writestr("setup-info.txt", f"product={product_id}\nversion={version}\n")
        for path in files:
            rel = path.relative_to(payload_dir).as_posix()
            if rel == "setup-info.txt":
                skipped += 1
                continue
            z.write(path, rel)
    if skipped:
        print("注意：payload 里原有的 setup-info.txt 已忽略，改用构建脚本生成的内容。")
    return len(files) - skipped


def append_payload(setup_exe, zip_path, output):
    digest = hashlib.sha256()
    with open(output, "wb") as dst:
        with open(setup_exe, "rb") as src:
            while True:
                chunk = src.read(1 << 20)
                if not chunk:
                    break
                dst.write(chunk)
                digest.update(chunk)
        offset = dst.tell()
        with open(zip_path, "rb") as src:
            while True:
                chunk = src.read(1 << 20)
                if not chunk:
                    break
                dst.write(chunk)
                digest.update(chunk)
        trailer = TRAILER.pack(offset, MAGIC)
        dst.write(trailer)
        digest.update(trailer)
    return digest.hexdigest(), output.stat().st_size


def main():
    parser = argparse.ArgumentParser(description="生成带向导的自解压 Windows 安装程序。")
    parser.add_argument("--payload", required=True, type=Path, help="要安装的程序目录（原样打进安装包）")
    parser.add_argument("--config", type=Path, help="配置文件；默认用根目录或 Installer/ 下的 installer.config.json，找不到再用示例配置")
    parser.add_argument("--version", help="版本号；默认取配置里的 product.version")
    parser.add_argument("--out", type=Path, default=HERE / "dist", help="输出目录，默认 dist")
    parser.add_argument("--out-name", help="输出文件名；默认按配置的 build.outputNamePattern 生成")
    parser.add_argument("--setup-exe", type=Path, help="跳过编译，使用现成的 A11ySetup.exe")
    parser.add_argument("--keep-stage", action="store_true", help="保留临时目录，便于排查")
    args = parser.parse_args()

    config_path = args.config
    if config_path is None:
        candidates = [HERE / "installer.config.json", HERE / "Installer" / "installer.config.json"]
        config_path = next((p for p in candidates if p.exists()), HERE / "installer.config.example.json")
        if config_path.name.endswith(".example.json"):
            print("注意：正在使用示例配置 installer.config.example.json，产品名仍是占位符。")
            print("      正式打包前请复制成仓库根目录的 installer.config.json 并改成自己的内容。")

    config_path = config_path.resolve()
    config = load_config(config_path)
    product_id, name, app_exe, config_version = validate_config(config)
    version = (args.version or config_version or "0.0.0").strip()
    if not version:
        fail("版本号为空。")

    payload_dir = args.payload.resolve()
    if not (payload_dir / app_exe.replace("\\", "/")).exists():
        print(f"注意：payload 里找不到 product.appExe 指向的文件：{app_exe}")

    stage = Path(tempfile.mkdtemp(prefix="a11y-installer-"))
    try:
        if args.setup_exe:
            setup_exe = args.setup_exe.resolve()
            if not setup_exe.exists():
                fail(f"找不到指定的安装程序：{setup_exe}")
            check_no_payload(setup_exe)
            print(f"使用现成的安装程序：{setup_exe}")
            print("注意：--setup-exe 不会重新嵌入配置；请确认它已用同一份配置构建。")
        else:
            extra_props = []
            raw = os.environ.get("A11Y_SETUP_MSBUILD_PROPERTIES", "")
            extra_props = [p.strip() for p in raw.split(";") if p.strip()]
            setup_exe = build_setup(config_path, stage, extra_props)

        zip_path = stage / "payload.zip"
        file_count = make_payload_zip(payload_dir, zip_path, product_id, version)

        pattern = str((config.get("build") or {}).get("outputNamePattern") or "{name}_{version}_setup.exe")
        try:
            output_name = pattern.format(name=safe_filename(name), id=safe_filename(product_id), version=safe_filename(version))
        except (KeyError, ValueError) as exc:
            fail(f"build.outputNamePattern 无法使用：{exc}")
        output_name = safe_filename(output_name, "setup.exe")
        if not output_name.lower().endswith(".exe"):
            output_name += ".exe"
        if args.out_name:
            output_name = safe_filename(args.out_name, "setup.exe")
            if not output_name.lower().endswith(".exe"):
                output_name += ".exe"

        out_dir = args.out.resolve()
        out_dir.mkdir(parents=True, exist_ok=True)
        output = out_dir / output_name
        digest, size = append_payload(setup_exe, zip_path, output)
        sidecar = output.with_name(output.name + ".sha256")
        sidecar.write_text(f"{digest}  {output.name}\n", encoding="utf-8")

        print()
        print(f"配置：{config_path}")
        print(f"产品：{name}（{product_id}）  版本：{version}")
        print(f"payload：{payload_dir}（{file_count} 个文件）")
        print(f"输出：{output}（{size / 1048576:.1f} MB）")
        print(f"SHA256：{digest}")
        print(f"校验文件：{sidecar}")
        print(f"标记：{MAGIC.decode('ascii')}  偏移：{size - (zip_path.stat().st_size + TRAILER.size)}")
    finally:
        if args.keep_stage:
            print(f"临时目录已保留：{stage}")
        else:
            shutil.rmtree(stage, ignore_errors=True)


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8")
        except AttributeError:
            pass
    main()
