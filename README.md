# I18n Overrider

I18n Overrider 是一个 SMAPI 加载器模组，让翻译内容包可以覆盖其他模组的翻译文本，而不需要修改目标模组。

## 下载

- [Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/56409)

## 功能

- 翻译包声明目标模组后，只覆盖该模组的文本，其他模组不受影响。
- 目标可以是普通模组、**内容包**（例如 Content Patcher 内容包），也可以是 **I18n Overrider 自身**；内容包只覆盖它通过 `{{i18n}}` 令牌读取的文本。
- 按游戏当前语言读取翻译文本；没有可用文本时，保持目标模组原文。
- 支持 `{{token}}` 占位符，例如 `{{optionName}}`。
- 兼容目标模组先用 `ContainsKey` 判断翻译是否存在、再调用 `Get` 的写法。
- `GetKeys` / `GetTranslations` 的列表结果也会反映翻译包覆盖，并包含翻译包独有的键。
- `GetInAllLocales` 的多语言结果也会合并翻译包的覆盖文本。
- 同一个目标模组可以安装多个翻译包。
- 可以按目标调整翻译包与目标自身文本的优先顺序。
- 可以在 GMCM 中临时启用/禁用单个翻译包，不会删除或移动翻译包文件。
- 提供 `i18noverrider audit` 命令，可查看当前语言的覆盖来源、缺失键、冲突和空文本。
- 翻译包与加载器分离，新增语言不需要更新目标模组。

## 安装

1. 安装 SMAPI 4.x。
2. 解压 I18n Overrider 到游戏的 `Mods/I18nOverrider` 文件夹。
3. 将翻译包解压到 `Mods` 下的任意位置。
4. 启动游戏。

## 翻译包格式

一个翻译包只需要两部分：`manifest.json` 和 `i18n` 文件夹。

### 文件结构

```
Mods/
└── ExampleTranslationPack/   （翻译包文件夹，名称任意，可放在 Mods 下任意位置）
    ├── manifest.json         （声明 ContentPackFor 和 TargetModID）
    └── i18n/
        ├── zh.json           （中文）
        ├── de.json           （德语）
        └── pt-BR.json        （巴西葡萄牙语）
```

`i18n` 里每个文件对应一种语言，内容是一层扁平的 `"键": "文本"`，只放实际提供的语言文件。

仓库根目录的 `ExampleTranslationPack/` 就是这套结构的最小模板：复制后改 `manifest.json` 的 `UniqueID`、`TargetModID`，再按语言填写 `i18n` 下的文件即可。模板里的 `TargetMod.UniqueID`、`Nexus:???` 都是占位符，记得替换。

### manifest.json

```json
{
  "Name": "示例翻译",
  "Author": "YourName",
  "Version": "1.0.0",
  "Description": "目标模组的示例翻译。",
  "UniqueID": "YourName.ExampleTranslation",
  "UpdateKeys": [],
  "ContentPackFor": {
    "UniqueID": "CuteCat233.I18nOverrider"
  },
  "Custom": {
    "I18nOverrider": {
      "TargetModID": "TargetMod.ID"
    }
  }
}
```

- `ContentPackFor.UniqueID` 固定为 `CuteCat233.I18nOverrider`。
- `Custom.I18nOverrider.TargetModID` 填目标模组的 `UniqueID`，也可以指向内容包的 `UniqueID`（例如 `FlashShifter.StardewValleyExpandedCP`），或者指向加载器自身 `CuteCat233.I18nOverrider`。一个翻译包只能声明一个目标。
- 指向加载器自身时，可以补充或覆盖 I18n Overrider 自己的菜单文本（键为 `config.note`、`config.section.target`、`config.rank.highest`、`config.rank.lowest`）。不能指向另一个 I18n 翻译包，也不能指向翻译包自己。
- `UpdateKeys` 留空 `[]` 表示不检查更新；如果翻译包也发布在 Nexus 上，可以填写自己的 `"Nexus:<模组 ID>"`。加载器自己的 manifest 使用 `"UpdateKeys": [ "Nexus:56409", "GitHub:CuteCat233/I18nOverrider" ]`，SMAPI 会据此提示新版本。

### i18n 文本

翻译文本放在翻译包自己的 `i18n` 文件夹中，例如 `i18n/zh.json`：

```json
{
  "some.key": "翻译文本",
  "some.token.key": "你好，{{name}}"
}
```

- 文件名使用 SMAPI 的语言代码（`zh`、`de`、`pt-BR` 等）。
- 键必须与目标模组读取的键一致。
- 翻译包中**一定不要添加** `default.json`（它是所有语言的回退，会导致文本在其他语言下也生效）。

## Content Patcher 覆盖

CP 内容包本身没有代码，文本只有在被 `{{i18n: key}}` 令牌读取时才会经过 SMAPI 翻译接口：

- 使用 `{{i18n}}` 的事件、对话文本：可以被覆盖。
- 直接写死在 `content.json` 里的事件文本、对话文本：没有翻译键，无法覆盖。

## 调整翻译包顺序

默认按翻译包的 `UniqueID` 升序，目标模组自己的文本排在最后。需要调整时，在 `Mods/I18nOverrider/config.json` 里写：

```json
{
  "Order": {
    "TargetMod.UniqueID": [ "B.Translation", "C.Translation", "@self" ]
  }
}
```

- 数组从高到低排列；没列出的翻译包按 `UniqueID` 追加在后面。
- `@self` 表示目标模组自己的文本，只有当前语言真的定义了某个 key 时才参与；只回退到 `default.json` 的文本不算。
- 装了 Generic Mod Config Menu 时也可以直接改：每个目标一节，用下拉框给每个候选排名次；保存关闭后生效。

### 启用/禁用翻译包

不想使用某个翻译包时，不需要删除文件。可以在 GMCM 中取消勾选，或在 `config.json` 中写：

```json
{
  "DisabledPacks": [ "B.Translation" ]
}
```

- 填翻译包的 `UniqueID`；
- 被禁用的包仍保留原排名，重新启用后回到原位置；
- 禁用只会让加载器跳过该包，不会阻止 SMAPI 加载该翻译包；
- 修改后保存关闭生效；CP 已缓存的事件/对话仍需重新读档。

## 审计命令

在 SMAPI 控制台运行：

```text
i18noverrider audit
i18noverrider audit TargetMod.UniqueID
```

- 不指定目标时审计所有已登记的目标；
- 报告当前游戏语言下的目标键数、生效键数、翻译包独有键、未被任何启用包覆盖的键、多包冲突和空文本；
- 每个键显示最终的来源（`@self` 或翻译包 `UniqueID`）和生效文本；
- 只读，不会修改配置或翻译结果；
- 只审计当前语言；如果目标模组还没有取过任何翻译，命令会提示先进入一次相关界面再运行。

## 注意事项

- 目标模组（或内容包）必须已加载；目标未加载时，对应翻译包会被忽略。
- `TargetModID` 不能指向另一个 I18n 翻译包，也不能指向翻译包自己；指向加载器自身是允许的例外。
- 会改变按翻译键获取到的文本以及 `ContainsKey`、`GetKeys`、`GetTranslations`、`GetInAllLocales` 的结果。
- 只处理使用 SMAPI 翻译接口的文本；游戏本体文本、`Strings/*` 数据或未使用该接口的文本不会被覆盖。
- 目标模组如果在启动时缓存了文本，覆盖可能不会生效。
- 调整顺序后，普通模组的文本即时生效；CP 内容包已经生成并缓存的事件/对话需要重新读档才会更新。
- 新增或删除翻译包后需要重启游戏。
- 多个翻译包指向同一目标时，默认按翻译包 `UniqueID` 排序，使用第一个有可用文本的包（可以在上面调整顺序）。
- 启动后可以在 SMAPI 日志里确认是否生效：`Discovered … target mod(s) have overrides` 表示已登记覆盖；`targets '…', but that mod isn't loaded` 表示 `TargetModID` 写错或目标未安装。

## 从源码构建

需要 .NET 6 SDK、已安装 SMAPI 的游戏环境，以及 ModBuildConfig 能定位到的游戏目录。

```powershell
dotnet build I18nOverrider.sln
```

## 许可证

本项目使用 [MIT License](LICENSE)。
