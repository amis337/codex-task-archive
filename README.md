# Codex 任务归档工具

这个工具按 SHA-256 把内容相同的文件归到一起，使用 ZIP 和 age 分卷保存。每个分卷只保存一份相同内容。恢复时根据索引把文件复制到各自的相对路径。

## 恢复环境

使用 Windows、PowerShell 7.4 或更高版本，并安装 [age](https://github.com/FiloSottile/age)。使用新格式密钥时请使用 age 1.4 或更高版本。恢复前要有对应的私钥、加密索引和所需分卷。只下载公开仓库无法恢复文件。

请在仓库以外的本机目录操作。私钥和解密后的索引都应保密。索引内含原始目录名。公开存放的密文会暴露大小、发布时间和分卷数量。密钥泄露后，他人可能从已经下载的副本中还原文件。

## 操作步骤

1. 用可信渠道保存的 SHA-256 核对下载的索引和分卷。
2. 在新的本机目录解密索引。下列示例假设命令行工具在 PATH 中，工作目录中已有工具、密文文件和单独存放的密钥路径。示例目录名称可按需更改。

~~~powershell
age -d -i ..\keys\identity.txt -o catalog.zip catalog.zip.age
~~~

3. 查看索引里的 roots.tsv 和 files.tsv，根据目录编号及相对路径查到需要的 Volume 编号。objects.tsv 记录每份内容的 SHA-256、字节数、引用次数和源位置。
4. 先校验一个分卷。校验会在临时目录解密 ZIP，完成后移除临时 ZIP。

~~~powershell
.\Volume.ps1 -Catalog .\catalog.zip -Volume 0001 -VolumePath .\part-0001.zip.age -Identity ..\keys\identity.txt
~~~

5. 如需恢复，指定一个尚不存在的目录。程序会在目录编号下重建相对路径，逐个读回并校验。每个分卷使用不同的输出目录。

~~~powershell
.\Volume.ps1 -Catalog .\catalog.zip -Volume 0001 -VolumePath .\part-0001.zip.age -Identity ..\keys\identity.txt -NewDirectory .\restored-0001
~~~

需要时用 -ScratchDirectory 指定临时目录，用 -Age 指定 age 程序路径。请为临时解密和重复文件的还原留出足够磁盘空间。请使用可信索引和空目录，不要直接覆盖工作中的工程。

## 打包

索引为 UTF-8 制表符分隔的三个表组成的 ZIP。roots.tsv 记录 RootID 和 LocalFolder。files.tsv 按顺序记录 RootID、RelativePath、SHA256、Length、ModifiedUtcTicks、CreatedUtcTicks、Volume。objects.tsv 按顺序记录 Volume、SHA256、Length、Copies、FirstRootID、FirstRelativePath。目录编号格式为 T 加三位数字，分卷号为四位数字。首行为字段名。SHA-256 使用大写十六进制。

~~~powershell
.\Volume.ps1 -Catalog .\catalog.zip -Volume 0001 -VolumePath .\part-0001.zip.age -RecipientFile ..\keys\recipient.txt
~~~

工具不自动发布、不覆盖原件、不删除任何源文件。打包报错时输出可能不完整，必须通过恢复校验才能使用。仅处理索引中记录的普通文件内容和相对路径，不还原系统权限、目录链接、NTFS 备用数据流或空目录。
