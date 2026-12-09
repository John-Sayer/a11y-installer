# 安全策略

## 支持的版本

当前 `main` 分支接收安全修复。

## 报告漏洞

请不要在公开 Issue 中粘贴可利用细节、真实安装包、payload、产品密钥或个人路径。

优先使用 GitHub 的私密漏洞报告：

https://github.com/John-Sayer/a11y-installer/security/advisories/new

如果该入口不可用，请开一个不含敏感信息的 Issue，说明需要私密渠道。

## 范围

- 压缩包解压的路径穿越（Zip-Slip）；
- 安装目录校验绕过，导致覆盖或删除无关目录；
- 注册表键校验绕过，导致误删 `Uninstall` 子树之外的键；
- 卸载标记或产品 ID 校验绕过；
- 诊断脚本读取或写出敏感信息，或意外联网；
- 构建脚本和依赖链。

## 不在范围

- 被安装的应用本体、payload 内容及其许可证；
- Windows、.NET Framework 或读屏软件自身的漏洞；
- 用户自己把真实配置、安装包或个人信息提交到公开仓库。
