# 图片像素调整

一款中文 Windows 小工具，用于按像素尺寸批量调整 JPG、PNG 和 BMP 图片。

## 下载和使用

在 [Releases](../../releases) 下载 `ImagePixelResizer.exe`，双击运行。

1. 把图片拖进窗口，或点击「添加图片…」。
2. 选择调整方式并输入目标像素尺寸。等比缩放会按选中图片自动补齐另一项。批量导出时，每张图都按自己的比例计算，以最后手动编辑的宽或高为准。
3. 选择格式和导出目录，点击「批量导出」。默认目录是第一张图片所在目录下的「调整后的图片」。重名的输出文件会自动加编号，原图会保留。

需要固定输出宽高时，可以选择「拉伸到指定尺寸」或「居中裁剪」。导出为 PNG 时可保留透明背景。

## 构建

在带有 .NET Framework 4.x 的 Windows 上运行以下命令。生成的文件位于 `dist/ImagePixelResizer.exe`。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```
