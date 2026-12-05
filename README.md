# I18n Overrider

I18n Overrider 是一个 SMAPI 加载器模组，让翻译内容包可以覆盖其他模组的翻译文本，而不需要修改目标模组。

## 功能

- 翻译包声明目标模组后，只覆盖该模组的文本，其他模组不受影响。
- 目标可以是普通模组，也可以是**内容包**（例如 Content Patcher 内容包）；内容包只覆盖它通过 `{{i18n}}` 令牌读取的文本。
- 按游戏当前语言读取翻译文本；没有可用文本时，保持目标模组原文。
- 支持 `{{token}}` 占位符，例如 `{{optionName}}`。
- 兼容目标模组先用 `ContainsKey` 判断翻译是否存在、再调用 `Get` 的写法。
- 同一个目标模组可以安装多个翻译包。
- 翻译包与加载器分离，新增语言不需要更新目标模组。

## 安装

1. 安装 SMAPI 4.x。
2. 下载并解压 I18n Overrider 到游戏的 `Mods/I18nOverrider` 文件夹。
3. 将翻译包解压到 `Mods` 下的任意位置。
4. 启动游戏。

## 翻译包格式

翻译包的 `manifest.json` 需要通过 `ContentPackFor` 指向加载器，并在 `Custom.I18nOverrider.TargetModID` 中声明目标模组：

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
      "TargetModID": "spacechase0.GenericModConfigMenu"
    }
  }
}
```

翻译文本放在翻译包自己的 `i18n` 文件夹中，例如 `i18n/zh.json`：

```json
{
  "some.key": "翻译文本",
  "some.token.key": "你好，{{name}}"
}
```

文件名使用 SMAPI 的语言代码（`zh`、`de`、`pt-BR` 等），`default.json` 是所有语言都缺失时的回退文本。

示例里的 `"UpdateKeys": []` 表示不检查更新；如果翻译包也发布在 Nexus 上，可以改成自己的 `"Nexus:<模组 ID>"`。加载器自己的 manifest 使用 `"UpdateKeys": [ "Nexus:56409" ]`，SMAPI 会据此提示新版本。

`TargetModID` 必须与目标模组 `manifest.json` 中的 `UniqueID` 一致，也可以指向内容包的 `UniqueID`（例如 `FlashShifter.StardewValleyExpandedCP`）。一个翻译包只能声明一个目标。

## 覆盖内容包（Content Patcher）

内容包本身没有代码，它的文本只有在被 `{{i18n: key}}` 令牌读取时才会经过 SMAPI 翻译接口：

```json
{
  "Action": "EditData",
  "Target": "Data/Events/Town",
  "Entries": {
    "MyMod.Event/t 600 2600": "continue/speak Abigail \"{{i18n: event.line}}\"/end"
  }
}
```

此时 Content Patcher 会用**该内容包自己的**翻译助手读取 `event.line`，I18n Overrider 可以拦截并替换这个结果。翻译包里写相同的键即可。

注意这只对 `{{i18n}}` 生效：直接写死在 `content.json` 里的事件文本、对话文本没有翻译键，无法被覆盖。

## 注意事项

- 目标模组（或内容包）必须已加载；目标未加载时，对应翻译包会被忽略。
- 会改变按翻译键获取到的文本以及 `ContainsKey` 的结果；不会改变 `GetKeys`、`GetTranslations` 等翻译列表查询结果。
- 只处理使用 SMAPI 翻译接口的文本；游戏本体文本、`Strings/*` 数据或未使用该接口的文本不会被覆盖。
- 目标模组如果在启动时缓存了文本，覆盖可能不会生效。
- 新增或删除翻译包后需要重启游戏。
- 多个翻译包指向同一目标时，会按翻译包 `UniqueID` 排序，使用第一个有可用文本的包。
- 启动后可以在 SMAPI 日志里确认是否生效：`Discovered … target mod(s) have overrides` 表示已登记覆盖；`targets '…', but that mod isn't loaded` 表示 `TargetModID` 写错或目标未安装。

## 从源码构建

需要 .NET 6 SDK、已安装 SMAPI 的游戏环境，以及 ModBuildConfig 能定位到的游戏目录。

```powershell
dotnet build I18nOverrider.sln
```

## 许可证

本项目使用 [MIT License](LICENSE)。
