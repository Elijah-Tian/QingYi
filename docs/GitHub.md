# GitHub 提交与更新

## 在已有仓库里提交改动

在项目根目录打开 PowerShell。先确认远程地址、分支和工作区，再从远程同步。

```powershell
git remote -v
git status -sb
git pull --ff-only
```

如果有尚未保存的修改，先整理本地工作，再同步。同步遇到分叉时先查看差异，避免强制推送。

修改后运行离线测试。按本次实际改动选择文件加入暂存区。例如只更新 README 时执行以下命令。

```powershell
dotnet run --project tests
git add -- README.md
git diff --cached --check
git diff --cached --stat
git diff --cached
git commit -m "更新使用说明"
git push
```

上传后用 `git status -sb` 检查本地分支与远端的关系。用 `git rev-parse HEAD` 和 `git ls-remote origin refs/heads/main` 比对完整提交编号。

## 首次上传到自己的空仓库

已有 `origin` 的项目跳过本节。若从源码压缩包开始，在 GitHub 新建空仓库，建议选择 **Private**。不要预先添加 README、许可证或忽略文件。将下面的占位地址替换为你的 HTTPS 仓库地址。

```powershell
git init -b main
git add -- .gitignore .gitattributes README.md docs src tests verification packaging
git diff --cached --check
git diff --cached --stat
git diff --cached --name-only
git commit -m "导入轻译源码和文档"
git remote add origin https://github.com/OWNER/REPO.git
git push -u origin main
```

如果本地已存在提交，从添加远程地址开始即可。登录可使用 Git Credential Manager 的浏览器授权。不要把令牌写进仓库地址、脚本、配置或截图。

## 提交前检查

- 核对作者邮箱。希望隐藏私人邮箱时，将 GitHub 邮箱设置中提供的 noreply 地址设置为本仓库的 `user.email`。
- 检查新增文件中有没有账号、访问令牌、真实聊天内容、个人路径、签名私钥和包含敏感内容的截图。文档截图使用固定测试样例。
- `.gitignore` 排除编译产物、临时测试目录、数据库、环境变量和本机设置。它不会自动移除已提交的文件。可用下列命令检查规则。

```powershell
git check-ignore -v dist/QingYi.exe .qa/test.log src/bin/test.dll history.sqlite preferences.json .env
git ls-files -ci --exclude-standard
```

第二条命令正常应无输出。安装包和免安装程序单独放在本地 `dist`。如果确实需要发布可下载的版本，在核对仓库可见性、版本号和校验值后，可将它们作为 GitHub Release 附件上传。不要用 `git add -f dist` 把大文件写进提交历史。
