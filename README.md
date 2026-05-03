# psv-Phyre-texture

PSV/GXM/GXT `.dds.phyre` 纹理查看、导出、PNG 导入工具。

## 当前范围

- 只处理 PSV 小端 `RYHP` + `GXM` 平台文件。
- 当前 `platform_data` 只支持 `GXT` 容器。
- 当前项目主体已经切到 PSV 解析链，不再以 PS3/GCM 为目标维护。

## 当前功能

- 打开目录时只扫描当前目录下的 `*.dds.phyre`，不自动递归。
- 左侧显示当前目录的子目录；双击或按 Enter 进入，`..` 返回上一级。
- 批量导出和批量导入会递归处理所有子目录。
- 左侧只显示文件名；尺寸、格式、payload 大小显示在底栏。
- 点击条目可预览图片，预览方向默认做上下翻转。
- 右键导出当前 PNG。
- 右键导入当前 PNG。
- 批量导出会写 `dds.xml`，只记录 PNG 文件 MD5，用于批量导入时跳过未修改 PNG。
- 批量导入不会写回原始目录，只会把真正修改过的 `.dds.phyre` 输出到补丁输出目录。
- 导入前会比较原图像素和导入 PNG 的 MD5；像素完全一致则跳过写入。
- 单文件直接写回时只会自动创建一次 `.bak`。

## 当前已支持格式

- `0x0C`: `U8U8U8U8`
- `0x85`: `UBC1 / BC1 / DXT1`
- `0x86`: `UBC2 / BC2 / DXT3`
- `0x87`: `UBC3 / BC3 / DXT5`

## 当前限制

- `RAWL/RAWS` 还未实现。
- 还没有完整覆盖全部 GXM 格式。
- 个别样本如果显示异常，需要继续对照 `GXT` entry 字段和 SDK 行为补格式支持。

## 使用方式

双击 `psv-Phyre-texture.exe` 使用 GUI。

命令行：

```powershell
psv-Phyre-texture.exe export <phyre-dir> <png-out-dir>
psv-Phyre-texture.exe import <phyre-dir> <png-dir> <patched-phyre-out-dir>
```

## 发布

```powershell
dotnet build .\psv-Phyre-texture.csproj -c Release
dotnet publish .\psv-Phyre-texture.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```

输出：

```text
publish\psv-Phyre-texture.exe
```

这是 framework-dependent 单文件，不内置 .NET Runtime。
