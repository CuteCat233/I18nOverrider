# I18n Overrider 最小复现包

验证一件事：**Content Patcher 内容包用 `{{i18n}}` 写的事件/对话文本，能否被 I18n Overrider 的翻译包覆盖。**

复现包由四个部分组成：

| 文件夹 | 作用 |
| --- | --- |
| `mods/[CP] I18nReproPack` | Content Patcher 内容包（`Repro.I18nCpPack`），往 `Data/Events/Town` 和 `Data/ExtraDialogue` 写入 `{{i18n:...}}` 文本 |
| `mods/[I18n] I18nReproOverride` | I18n Overrider 翻译包（`Repro.I18nOverridePack`），`TargetModID` 指向上面那个内容包 |
| `mods/ReproProbe` | 探针模组，读取最终资产并把结果写到 `repro-result.txt` |
| `Probe/` | 探针的源码 |

## 预期结果

游戏语言为中文时：

- 不安装 `[I18n]` 翻译包（或使用 1.1.0 及更早版本）：Content Patcher 显示自己包里的 `CP-ZH`，探针结果为 `FAIL`。
- 安装翻译包（1.2.0 及以上）：显示翻译包里的 `OVERRIDE-ZH`，探针结果为 `PASS`。

`OVERRIDE` 是判定标记：只要最终文本包含它，就说明 `{{i18n}}` 的返回值确实被 I18n Overrider 替换了。

## 运行

```powershell
pwsh -File .\run-repro.ps1
```

脚本会：

1. 编译 I18n Overrider 和探针；
2. 在 `runtime-mods/` 下组装一份临时 Mods 目录（Content Patcher + I18n Overrider + 三个复现模组），**不会动你正常的 Mods 目录**；
3. 用 `--mods-path` 启动 SMAPI（会弹出游戏窗口，跑到标题界面即可，脚本会自动关闭）；
4. 读取 `runtime-mods/ReproProbe/repro-result.txt` 并输出 `RESULT: PASS/FAIL`。

默认游戏目录是 `E:\Games\SteamLibrary\steamapps\common\Stardew Valley`，可用 `-GamePath` 覆盖；Content Patcher 默认从游戏 `Mods` 或 Stardrop 的 Selected Mods 复制，可用 `-ContentPatcherPath` 覆盖。

## 反向对照

去掉翻译包再跑一次，确认探针读到的是 Content Patcher 自己的文本，证明上面的 PASS 确实来自覆盖而不是测试本身：

```powershell
pwsh -File .\run-repro.ps1 -SkipOverridePack
```

预期输出 `dialogue|FAIL|CP-ZH`、`event|FAIL|...CP-EVENT-ZH...` 和 `CONTROL: PASS`。

## 手动验证事件

如果想亲眼看事件文本：用同样的 `runtime-mods` 启动游戏，把复现事件的条件改成可触发（例如把 `content.json` 里的 `f Abigail 9999999` 改成空条件），进入小镇触发事件，`Abigail` 说的就是最终文本。

## 结论说明

- 组件只对 `{{i18n}}` 生效；`content.json` 里直接写死的文本没有翻译键，无法被覆盖。
- 第二个 CP 包再改第一个包的事件时，最终文本仍由 CP 补丁顺序决定，I18n Overrider 不参与；它只能替换 `{{i18n}}` 那次查询的返回值。
