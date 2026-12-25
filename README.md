# psv-Phyre-texture

[English](#english) | [中文](#中文)

---

<a id="english"></a>

## English

A viewer, exporter, and PNG importer for PSV/GXM/GXT `.dds.phyre` textures.

### Scope

- Handles little-endian PSV `RYHP` + `GXM` files only.
- Currently supports `GXT` containers for `platform_data`.
- Maintained specifically for the PSV pipeline (for PS3/GCM, use `ps3-Phyre-texture`).

### Features

- Opening a folder scans only `*.dds.phyre` in the current folder (non-recursive).
- Subfolders appear in the left pane; double-click or press Enter to enter, `..` to go up.
- Batch export and import process all subdirectories recursively.
- Preview is vertically flipped by default to match normal viewing orientation.
- Right-click to export or import the selected PNG.
- Batch export writes `dds.xml` with PNG MD5 hashes so batch import skips unchanged PNGs quickly.
- Batch import never overwrites source files; only modified `.dds.phyre` files are written to the patch output directory.
- Pixel-level MD5 comparison skips writes when decoded pixels match the imported PNG.
- Single-file in-place writes create a one-time `.bak` backup.

### Supported Formats

- `0x0C`: `U8U8U8U8`
- `0x85`: `UBC1 / BC1 / DXT1`
- `0x86`: `UBC2 / BC2 / DXT3`
- `0x87`: `UBC3 / BC3 / DXT5`

### Current Limitations

- `RAWL/RAWS` containers are not yet implemented.
- Full coverage of all GXM texture formats is still in progress.

### Usage

Double-click `psv-Phyre-texture.exe` for GUI mode.

CLI mode (messages automatically adapt to the system UI culture):

```powershell
psv-Phyre-texture.exe export <phyre-dir> <png-out-dir>
psv-Phyre-texture.exe import <phyre-dir> <png-dir> <patched-phyre-out-dir>
psv-Phyre-texture.exe selftest <sample_formats.txt>
```

### Build & Publish

```powershell
dotnet build .\psv-Phyre-texture.csproj -c Release
dotnet publish .\psv-Phyre-texture.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```

Output: `publish\psv-Phyre-texture.exe` (framework-dependent single-file build; requires .NET 8 Runtime).

---

<a id="中文"></a>

## 中文

PSV/GXM/GXT `.dds.phyre` 纹理查看、导出、PNG 导入工具。

### 当前范围

- 只处理 PSV 小端 `RYHP` + `GXM` 平台文件。
- 当前 `platform_data` 只支持 `GXT` 容器。
- 专门维护 PSV 解析链（PS3/GCM 请使用 `ps3-Phyre-texture`）。

### 当前功能

- 打开目录时只扫描当前目录下的 `*.dds.phyre`，不自动递归。
- 左侧显示当前目录的子目录；双击或按 Enter 进入，`..` 返回上一级。
- 批量导出和批量导入会递归处理所有子目录。
- 点击条目可预览图片，预览方向默认做上下翻转。
- 右键导出/导入当前 PNG。
- 批量导出会写 `dds.xml`，只记录 PNG 文件 MD5，用于批量导入时跳过未修改 PNG。
- 批量导入不会写回原始目录，只会把真正修改过的 `.dds.phyre` 输出到补丁输出目录。
- 导入前会比较原图像素和导入 PNG 的 MD5；像素完全一致则跳过写入。
- 单文件直接写回时只会自动创建一次 `.bak`。

### 当前已支持格式

- `0x0C`: `U8U8U8U8`
- `0x85`: `UBC1 / BC1 / DXT1`
- `0x86`: `UBC2 / BC2 / DXT3`
- `0x87`: `UBC3 / BC3 / DXT5`

### 当前限制

- `RAWL/RAWS` 还未实现。
- 还没有完整覆盖全部 GXM 格式。

### 使用方式

双击 `psv-Phyre-texture.exe` 进入 GUI。

命令行模式（自动根据系统界面语言切换中英文提示）：

```powershell
psv-Phyre-texture.exe export <phyre-dir> <png-out-dir>
psv-Phyre-texture.exe import <phyre-dir> <png-dir> <patched-phyre-out-dir>
psv-Phyre-texture.exe selftest <sample_formats.txt>
```

### 构建与发布

```powershell
dotnet build .\psv-Phyre-texture.csproj -c Release
dotnet publish .\psv-Phyre-texture.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```

输出：`publish\psv-Phyre-texture.exe`（framework-dependent 单文件，不包含 .NET Runtime）。
