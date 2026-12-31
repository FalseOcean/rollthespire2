# RolltheSpire2

[English](https://github.com/FalseOcean/rollthespire2/blob/main/README.md) · 简体中文

RolltheSpire2（RT2）是一款为《杀戮尖塔 2》开发的游戏内种子搜索与随机结果预测工具。

[Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3755166888) · [GitHub 下载最新版](https://github.com/FalseOcean/rollthespire2/releases/latest)

支持 Windows 平台，兼容游戏正式版 **0.111.1** 与公开测试版 **0.115.0**，同一份安装包会根据游戏版本自动选择对应的规则。

## 种子搜索

根据自己想要的游戏体验，自由组合筛选条件，寻找符合要求的种子。

- 支持涅奥开局、先古、商店、战斗奖励、事件、Boss、地图、遗物及变牌等筛选条件。
- 支持单人及 2–4 人多人筛种，可以分别指定每位玩家的筛选条件，也可以直接读取当前游戏大厅。
- 支持 CPU 与 GPU 高速搜索，根据筛选条件和设备自动选择计算方式。
- 支持条件概率估算、搜索耗时估算及后台搜索。
- 支持搜索预设的保存与分享。

提供**简约**与**专业**两种操作模式。简约模式保留常用筛选条件，专业模式提供更完整的筛选条件及参数设置。两种模式可以随时切换，已设置的条件仍然生效。

## 种子分析

输入已有的种子，或直接从搜索结果中打开种子分析，查看该种子的开局、地图、先古、事件、商店、遗物及战斗奖励等信息。

可以调整部分选择，查看不同选择对后续结果的影响。

## 局内预测

根据当前对局的实际状态，提前查看各种随机操作的结果。

单人和多人可以分别设置操作预测，默认关闭多人预测。

- **关闭**：关闭操作预测。
- **公平**：仅预览读档后能在当前房间重试的操作。多人游戏由房主读档。
- **完整**：提供 RT2 所支持的全部操作预测。

另提供水晶球助手，支持根据目标奖励及金币预算规划翻格方案。

## 游戏机制百科

RT2 内置了一份关于《杀戮尖塔 2》随机机制的百科，介绍种子、随机数、卡牌奖励、遗物生成、事件及其他相关游戏机制。

界面和[最新版百科](https://github.com/FalseOcean/rollthespire2/tree/main/Texts)支持 16 种语言，默认跟随游戏，也可以在设置中选择。新增译文由 AI 协助完成。旧版百科保留中英文版本。

[中文百科](https://github.com/FalseOcean/rollthespire2/tree/main/Texts/zh/Encyclopedia) · [English Encyclopedia](https://github.com/FalseOcean/rollthespire2/tree/main/Texts/en/Encyclopedia)

## 兼容性

RT2 以原版游戏为主要支持对象，提供两种筛种与种子分析环境。

- **原版全解锁**：使用对应游戏版本的原版规则及全解锁内容，适合寻找和分享种子。
- **当前游戏内容**：读取实际游戏内容，尽可能支持存档解锁进度、自定义玩法及其他模组。

筛种与种子分析共用环境选择，两种环境分别保存筛种条件。

局内预测始终以当前实际对局为依据。

游戏版本更新或其他模组对随机数、卡池、事件及奖励规则的修改，可能影响筛选和预测结果。

## 安装与使用

### Steam 创意工坊

1. 打开 [RolltheSpire2 创意工坊页面](https://steamcommunity.com/sharedfiles/filedetails/?id=3755166888)，点击**订阅**。
2. 等待 Steam 下载完成，再启动游戏。如果游戏正在运行，请退出后重新启动。
3. 在游戏主菜单打开 **Mods（模组）**，启用 **RolltheSpire2**。如果游戏提示重启，按提示操作。
4. 回到主菜单，点击左上角的 **RolltheSpire2** 入口。

### 从 GitHub 手动安装（Windows）

1. 退出游戏，打开 [GitHub 最新发布页](https://github.com/FalseOcean/rollthespire2/releases/latest)，在 **Assets** 中下载 `RolltheSpire2-版本号.zip`。带有 `-source` 的 ZIP 及 `Source code` 均为源码包，无需下载。
2. 在 Steam 库中右键《杀戮尖塔 2》，选择**管理 → 浏览本地文件**。
3. 在游戏安装目录中找到 `mods` 文件夹。如果没有，请新建一个。
4. 解压安装包，将其中的 `RolltheSpire2` 文件夹放入 `mods`。

安装完成后，目录结构应如下所示。

```text
Slay the Spire 2/
└── mods/
    └── RolltheSpire2/
        ├── RolltheSpire2.dll
        └── RolltheSpire2.json
```

5. 启动游戏，在主菜单的 **Mods（模组）** 中启用 **RolltheSpire2**。
6. 按游戏提示重启后，即可从主菜单左上角打开 RT2。

### 更新与卸载

通过创意工坊安装的版本由 Steam 自动更新，取消订阅即可卸载。

手动安装的版本请在退出游戏后，用新版文件夹替换 `mods` 下的旧版文件夹。删除该文件夹即可卸载。

**请勿同时安装创意工坊版本与 GitHub 版本。** 切换安装方式时，请先移除原有版本。

### 基本使用

- 在游戏主菜单左上角打开 RT2，选择角色、进阶及筛选条件，点击「开始」进行搜索。
- 简约模式每次找 30 颗自然生成的 12 位种子。专业模式可在筛种页右上角的「搜索设置」中调整数量和执行顺序，或选择「扩展」来搜索 13、14 位种子。
- 点击 RT2 右上角的齿轮，可调整搜索起点、计算方式、后台搜索、语言及局内预测等设置。
- 开启「显示局内工具入口」后，可以通过对局右上角的骨骰图标打开水晶球助手及当前种子信息。
- 点击 RT2 左上角的图标或标题，可以查看更新公告及开发者说明。

## 使用前请了解

- 多人预测按照大厅席位对应各位玩家。换人或换席后，请重新读取大厅。
- 部分随机结果会受到先前操作的影响，实际结果可能随选择而变化。
- 等效速度和扫描量按所选种子范围折算。预计每颗用时是平均等待时间，实际耗时会有波动。
- 单人、多人及不同游戏环境所支持的功能可能有所不同。
- 开启地图有损快筛后，可能漏掉符合条件的种子。

## 问题反馈

如果遇到游戏崩溃、搜索失败、异常掉速或预测错误等问题，欢迎反馈。

如果搜到的种子与条件不符，从搜索结果或历史记录进入「种子分析」，点击左侧的「结果与筛选条件不符」，可以把这颗种子和原筛选条件一起带到反馈页。其他问题请从顶部打开「问题反馈」。

- 私下反馈可导出 ZIP，检查内容后发到 [rollthespire2@outlook.com](mailto:rollthespire2@outlook.com)。反馈包可能包含问题描述、日志和筛选条件，只保存在本机。
- [GitHub Issues](https://github.com/FalseOcean/rollthespire2/issues/new) 公开可见，请仅描述可公开的问题和复现步骤，勿附完整反馈包。

## 从源码构建

需要安装 **.NET 9 SDK** 及《杀戮尖塔 2》。

具体依赖、构建命令与输出位置请参阅 [BUILDING.md](https://github.com/FalseOcean/rollthespire2/blob/main/BUILDING.md)。

## 致谢

- 感谢 **James Zhou（[@JamesZhou233](https://github.com/JamesZhou233)）** 提供 GPU 执行与数据传输优化的思路和对照材料，帮助改进批量提交与缓冲复用。[PR #4](https://github.com/FalseOcean/rollthespire2/pull/4)
- 感谢 **Egoistic 今宵（[@shion0528](https://github.com/shion0528)）** 提供 CPU／GPU 筛选与开局模拟的优化实现和验证材料，帮助改进批量预筛与计算复用。[研究版本](https://github.com/shion0528/rollthespire2/releases/tag/v1.3.5-resource.17)

## 许可证

除另有说明外，RT2 的原创源码及随附项目文档采用 [MPL-2.0](https://github.com/FalseOcean/rollthespire2/blob/main/LICENSE) 许可证。

游戏内容及第三方材料保留各自的权利与许可，详见[来源与第三方通知](https://github.com/FalseOcean/rollthespire2/blob/main/THIRD_PARTY_NOTICES.md)。

RT2 是玩家自制的非官方 Mod，与 Mega Crit 无官方关联。
