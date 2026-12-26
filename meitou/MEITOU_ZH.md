# 在 MeitouClient 中使用 Nitoryu

*English: `MEITOU.md`. Русская версия: `MEITOU_RU.md`. 日本語: `MEITOU_JA.md`.*

*这份中文说明是机器翻译的。如果哪里读着别扭，欢迎在 Workshop 讨论区告诉我。*

大家好！Nitoryu 现在也能在 [MeitouClient](https://github.com/VlcekM/MeitouClient) 里运行了。还是同一个 Workshop 物品、同一个文件夹：在原版 Kenshi 里，RE_Kenshi 照旧加载 C++ 插件；在 Meitou 里，客户端加载它自己的 C# 版本。不需要另外安装任何东西。

内容和原版 Kenshi 里的一样：双持、段位、招式、格挡、动画、训练假人、设置和四种语言。存档可以在两边通用，双持技能、段位和按钮状态都跟着角色走。

## 需求

- **MeitouClient 0.46.2 或更新版本。** 在那里不需要 RE_Kenshi。
- **请关闭其他 Nitoryu 移植版**（`MeitouNitoryu`、`MeitouNitoryuPort`），已经不需要它们了。两个移植版不会同时运行：mod 列表里靠上的那个会启动，另一个游戏里会有提示。它们的等级会保留过来。

## 需要知道的

1. **可以联机，不过刚做好。** 所有人要用同一个版本的 mod。战斗设置以服务器为准，标记和动画各用各的。
2. **设置**就在游戏里：设置、MOD、Nitoryu。`Nitoryu.ini` 和 FCS 也有效，游戏内的页面优先。不需要 Mod Config Menu。
3. **有两项设置需要重启游戏**，提示里写了是哪两项。
4. **Nitoryu 的 C++ 附加插件在 Meitou 里不会加载。** 附加插件需要 C# 版本，API 在 `Nitoryu.Api.dll` 里。
5. **移除模组时：** 没有它存档也能正常读取，角色的数值会保留。但在没有模组的情况下存档后，已建造的配对训练假人会消失，因为 Meitou 会丢弃缺失模组的建筑。
6. **支持 NUE（Native UI Enhancement）。** 按钮在它的 Primary I 格子的角上。它的 Barter 页面不显示这些按钮。

## 出了问题怎么办

请在 Bug Reports 里写明：发生了什么、怎么重现、mod 列表、Meitou 版本，并附上客户端日志。另外请选中角色，在控制台输入 `nitoryu-status`，把结果也贴上，这很有帮助。

## 源代码

GPL-3.0。这个版本的源代码：https://github.com/enths0/Nitoryu/tree/meitou-v1.0.1/meitou
