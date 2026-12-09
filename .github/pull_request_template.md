## Summary

<!-- 这个 PR 解决什么问题？ -->

## Changes

- 

## Testing

- [ ] `dotnet build Installer\A11ySetup.csproj -c Release`
- [ ] `python -m unittest discover -s tests -v`
- [ ] `python tools\check_repo.py`

## Security impact

<!-- 是否改变路径校验、注册表键、卸载标记或解压行为？ -->

## Checklist

- [ ] 没有提交 payload、配置、构建产物或二进制文件
- [ ] 安全相关改动有测试或验证说明
- [ ] 目标机仍然只依赖 .NET Framework 4.8
