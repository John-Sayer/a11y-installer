# 贡献指南

## 报告问题

在 Issue 中说明：

- Windows 版本、.NET Framework / .NET SDK 版本；
- 是编译、安装、卸载还是诊断环节；
- 最小配置和复现步骤；删除产品名、安装路径、payload 和本机用户名；
- 期望结果、实际结果和相关日志。

不要提交真实安装包、payload、`installer.config.json`、`bin/`、`obj/`、`dist/` 或 exe/zip。

## 提交修改

1. Fork 仓库并从 `main` 创建分支。
2. 保持改动聚焦，一个 PR 解决一个问题。
3. 提交前运行：

```powershell
dotnet build Installer\A11ySetup.csproj -c Release
python -m unittest discover -s tests -v
python tools\check_repo.py
```

4. 改安装目录校验、注册表键、卸载标记或压缩包路径处理时，补对应测试或说明验证方法。
5. 在 PR 中说明改动、构建结果和安装/卸载影响。

## 代码风格

- 保持标准 WinForms 控件；不要换成自绘控件，除非同时说明读屏行为。
- 所有用户可见文案从配置读取，不写死在代码里。
- 不引入第三方运行时库；目标机只依赖 .NET Framework 4.8。
- 不提交 payload、构建产物、真实配置或二进制文件。

## 许可

提交的贡献按 Apache License 2.0 授权。你打包的 payload 仍适用其各自许可。
