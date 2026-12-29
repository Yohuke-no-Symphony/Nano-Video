# 完整工程模板

## Night Voyage sample project

Create [夜航 · Night Voyage](NightVoyage/README.md) to explore a landscape composition, a portrait variant and a second piece that shares the same title design. The default edition uses built-in effects. The optional programming edition adds a C# component, an editor tool and an HLSL material. Both editions create an independent project with local artwork, test signals and editable timelines.

The sample has its own creation command. The eight templates in `Builtin` remain available for starting a project or applying a layout to an existing piece.

## 内置模板

从「新建工程」窗口选择模板可创建完整工程。已有工程时，在「模板与节点组」双击模板可[沿用当前曲目新建时间轴](../docs/library.md)，方便切换标签比较画面。8 套内置模板均为 1920 × 1080、60 fps，含节点、连线、画面输出及导出参数。套用后可以自由改动节点，原模板保持不变。

## 只需主音轨

以下 6 套用「动态背景」绘制底图。导入自己的音频即可播放，无需曲绘、谱面或脚本。展开节点组后，可直接编辑未接线的数值框。

| 模板 | 可以尝试的调整 |
| --- | --- |
| [霓虹落日](Builtin/Builtin.NodeBackdropSunset.nvproj) | 两个图层变换分别绘制天际线与倒影。将倒影垂直缩放从 −0.134 改为 −0.2，拉长水中反光。 |
| [极光雪岭](Builtin/Builtin.NodeBackdropAurora.nvproj) | 音量经区间映射驱动镜像频谱的弧高。将输出终点从 95 降到 60 像素，收小弧度。 |
| [水墨远山](Builtin/Builtin.NodeBackdropInk.nvproj) | 用三次平滑把音量映射到 0.33 至 0.83 的不透明度。调低输出起点，让安静段的频谱变淡。 |
| [棱镜隧道](Builtin/Builtin.NodeBackdropPrism.nvproj) | 正反两层波形的垂直缩放为 0.108 和 −0.108。保持符号相反、绝对值相同可对称放大。 |
| [声波等高线](Builtin/Builtin.NodeBackdropContour.nvproj) | 比较音量与阈值 0.16，用数值分支切换粒子强度。降低阈值可让弱音也触发强档。 |
| [星轨日蚀](Builtin/Builtin.NodeBackdropOrbit.nvproj) | 同帧变量「公转角」让整圈每秒旋转 7 度。循环复制 24 份，每份相隔 15 度。改成 12 份时将间隔改为 30 度。 |

## 可配合乐谱和曲绘

| 模板 | 绑定方式 |
| --- | --- |
| [环形频谱与横条谱](Builtin/Builtin.LibraryRingAndBars.nvproj) | 导入主音轨、乐谱和一张曲绘。在音频输入节点上可另外选择 WAV 分析轨。横条默认按源轨道排布，可接入[轨道分组](../docs/note-groups.md)自定义显示。 |
| [弧形光轨舞台](Builtin/Builtin.LibraryLightTrailStage.nvproj) | 导入主音轨和 MIDI，在「画面 → 场景与镜头」给序章分配曲绘，按音乐分段在播放头处添加场景并填写标题和锚点。调整弧高节点可以同时修改光轨与镜像频谱。 |

若只导入音频，频谱可先工作。随后在「素材库」导入曲绘和谱面，选中相应节点完成绑定。分组规则由图或特效实例保存。可继续[插入节点组](../NodeGroups/README.md)、[练习分支与循环](../docs/visual-programming.md)或[保存个人模板](../docs/library.md)。
