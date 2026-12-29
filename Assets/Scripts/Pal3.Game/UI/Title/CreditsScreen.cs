// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Title
{
    using System;
    using Constants;
    using Input;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class CreditsScreen : MenuPage
    {
        private enum ActionId
        {
            Back, Roll, Signature, Repository
        }

        private static readonly (string Role, string Traditional)[] RemakeRoles =
        {
            ("复刻版主程序", "復刻版主程式"),
            ("复刻版美术和策划", "復刻版美術和策劃")
        };

        private static readonly (string Role, string Traditional, string Names)[] Credits =
        {
            ("出品人", "出品人", "李永进"),
            ("监制", "監製", "姚壮宪　张毅君"),
#if PAL3
            ("项目制作", "專案製作", "张孝全"),
            ("企划设计", "企劃設計", "王世颖"),
            ("企划", "企劃", "邵芸　于大为　梁虹　沈兆杰"),
            ("程序设计", "程式設計", "房燕良"),
            ("程序", "程式", "董广浩　刘业平"),
            ("美术设计", "美術設計", "张薇"),
            ("美术", "美術", "张天骥　姜军基　雷晟　许飞\n吕慧鸣　郑雯　袁芳　张帆\n东园动画工作室"),
            ("宣传协力", "宣傳協力", "陈文斌　郭炳宏　陈盈君"),
            ("剧情协力", "劇情協力", "吴欣叡"),
            ("片头动画", "片頭動畫", "林克敏　奥兹玛数字影像"),
            ("音乐", "音樂", "周志华（Musit）　骆集益（Musit）\n吕圣斐（Musit）　曾志豪　吴欣叡"),
            ("音效", "音效", "李想　潘建儒"),
            ("测试", "測試", "李想　唐亮　黄俭　宁少华　蔡至隆\n黄力军　刘宛倩　康智皓　郭彦廷　张壮汶\n胡富吉　蔡昭勇　刘珊珊　罗玉婷　刘佩琳\n曹锋　冯青岭　胡萍　居慧　孙凯　巫晓玉"),
            ("感谢", "感謝", "李威霄　张泽湘　江万江　付炎　蔡纪江\n金如冬　朱建华　陈卿　卢晨　杨振\n周晓路　王晓枫　高晓曦　水天姬　仇\n小飞　萧遥　圣灵披风")
#elif PAL3A
            ("制作人", "製作人", "张孝全"),
            ("主企划", "主企劃", "邵芸"),
            ("创意企划", "創意企劃", "王世颖"),
            ("剧情企划", "劇情企劃", "邵芸"),
            ("执行企划", "執行企劃", "李宁"),
            ("后制企划", "後製企劃", "李想"),
            ("企划", "企劃", "沈轶磊　张拯　贾卓伦"),
            ("主程序", "主程式", "董广浩"),
            ("战斗系统程序", "戰鬥系統程式", "董广浩"),
            ("辅助系统程序", "輔助系統程式", "余娜娜"),
            ("主美术", "主美術", "姜军基"),
            ("原创设定美术", "原創設定美術", "郑雯　雷晟\n博珈原创设计工作室"),
            ("执行制作美术", "執行製作美術", "张帆　吕慧鸣　许飞　姜军基"),
            ("美术", "美術", "方婷　袁芳　柳雨　陈彬　颜柳宁"),
            ("宣传协力", "宣傳協力", "李想　郭炳宏　陈盈君　张美雯"),
            ("片头动画", "片頭動畫", "林克敏\n奥兹玛数位影像工作室 OZ digital co.\n陈志超　陈尚柏　杨志邵　童玮民"),
            ("音乐", "音樂", "骆集益（Musit）　周志华（Musit）\n吕圣斐（Musit）　商育通（Musit）\n曾志豪　吴欣叡"),
            ("测试", "測試", "宁少华　蔡至隆　胡萍　孙凯\n陆淑坚　唐亮　居慧　石磊\n张超　高天　彭瑞　王越\n钱晶　刘嘉　陈黎黎　孙奉宜"),
            ("感谢", "感謝", "李易儒 ruru　张翰　桑毅　苏信璋\n陈文斌　于大为　房燕良　梁虹\n林凌　严磊　张薇　董博\n王幸莉　水天姬　真·杉原·冷气机\nRKY　仙剑ZM　Keung　LooOng\n中狐狸　玄翼　闲云野鹤　黄于修\nBeryl　lily*风铃草*　*~灵儿~*最爱\nLovestory阿宇　苍の龙　镇妖锄　Arfeo\n西风残雪（轩）　snoopy7877（幻魔之羽）\n陈思玮 suleyman　Sunny 洗衣机\nangel226（月凝镜）　tuder（津子）\nchupika（月之华）　jiunneder（备补）\ncindy（向研究所前进）")
#endif
        };

        private readonly SaveEditorGesture _editor = new();
        private Action _openEditor;
        private bool _expansion;
        private bool _traditional;
        private Action _back;
        private Rect _safe;
        private TitleLogo _logo;
        private VisualElement _roll;
        private Label _toggle;
        private Label _keys;
        private float _offset;
        private float _end;
        private float _resume;
        private bool _paused;

        private string T(string zh, string tw) => _traditional ? tw : zh;

        private string ToggleLabel => _paused ? T("继续滚动", "繼續滾動") : T("暂停滚动", "暫停滾動");

        internal static CreditsScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            bool expansion, bool traditional, Func<bool> canUse, Action back, Action openEditor) =>
            Open<CreditsScreen>(owner, "Library", input, prompts, canUse, s =>
            {
                s.InitPage(expansion);
                s._expansion = expansion;
                s._traditional = traditional;
                s._openEditor = openEditor;
                s._back = back;
                var landscape = s.Root.Q<Image>("landscape");
                landscape.image = Load<Texture2D>("UI/Options/" + (expansion ? "Spring" : "Tower"));
                landscape.scaleMode = ScaleMode.ScaleAndCrop;
                landscape.style.opacity = .76f;
                s.Root.RegisterCallback<WheelEvent>(e =>
                {
                    if (s.Ready)
                        s.Scroll(s._offset + e.delta.y * s._unit);
                });
                s.Layout();
            });

        protected override bool AcceptsPointer(VisualElement target) => target.userData is ActionId;

        protected override bool CanDrag(VisualElement target) => target == _roll.parent;

        protected override void OnDrag(VisualElement target, Vector2 origin, Vector2 position) =>
            Scroll(_offset + PreviousDragPosition.y - position.y);

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (command == MenuCommand.Back || command == MenuCommand.Confirm && target?.userData is ActionId.Back)
                _back();
            else if (command == MenuCommand.Confirm && target?.userData is ActionId.Repository)
                Application.OpenURL(GameConstants.GithubRepoUrl);
            else if (command == MenuCommand.Confirm && target?.userData is ActionId.Signature)
            {
                if (_editor.Tap())
                    _openEditor();
            }
            else if (command == MenuCommand.Confirm)
            {
                _paused = !_paused;
                _toggle.text = ToggleLabel;
                _resume = 0;
            }
            else if (command is MenuCommand.Previous or MenuCommand.Next)
                Scroll(_offset + (command == MenuCommand.Next ? 1 : -1) * _unit * 4.6f);
        }

        private void Scroll(float offset)
        {
            // Only autoplay rolls the final names off the screen before returning.
            float lastPage = _end - _roll.parent.layout.height;
            _offset = Mathf.Clamp(offset, 0, Mathf.Max(_offset, lastPage));
            _resume = Time.unscaledTime + 1.5f;
        }

        private (float Offset, float Height) _lastRoll;

        protected override void OnInputReset() => _editor.Reset();

        protected override void OnFrame()
        {
            if (Ready && _editor.Held())
            {
                _openEditor();
                return;
            }
            if (_safe != SafeArea(GameViewport.Bounds, Screen.width, Screen.height))
                Layout();
            _logo.Animate(Time.unscaledTime);
            if (Ready && !_paused && !PointerPressed && Time.unscaledTime > _resume)
            {
                _offset += Mathf.Min(.1f, Time.unscaledDeltaTime) * _unit * 1.12f;
                if (_offset >= _end)
                {
                    _back();
                    return;
                }
            }
            float height = _roll.parent.layout.height;
            if (_lastRoll == (_offset, height))
                return;
            _lastRoll = (_offset, height);
            _roll.style.translate = new Translate(0, -_offset);
            for (int i = 0; i < _roll.childCount; i++)
            {
                var item = _roll[i];
                float center = item.layout.center.y - _offset;
                float edge = Mathf.Min(center, height - center);
                item.style.opacity = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, 1.65f * _unit, edge));
            }
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _keys.text = prompts.Mode is MenuDevice.Pointer or MenuDevice.Touch ? "" :
                $"↑ ↓  {T("滚动", "滾動")}     {prompts.Confirm}  {T("暂停 / 继续", "暫停 / 繼續")}";
        }

        private void Layout()
        {
            float progress = _end > 0 ? _offset / _end : 0;
            string keys = _keys?.text;
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            _page.Clear();
            bool tall = _safe.width < _safe.height;
            float w = Mathf.Min(_safe.width * .89f, _safe.height * 1.7f);
            float h = _safe.height * .91f;
            float u = _unit = Mathf.Min(w / (tall ? 29 : 59), h / 35);
            float x = _safe.center.x - w / 2;
            float y = _safe.center.y - h / 2;
            float line = Mathf.Max(44, u * 3);
            BackButton(new Rect(x, y, w, line), line, y + line / 2, ActionId.Back);
            Text(_page, T("制作群", "製作群"), new Rect(x + line + .55f * u, y, 7 * u, line), 1.46f);
            float footer = y + h - line;
            Box(_page, new Rect(x, y + line, w, 1), "line");
            Box(_page, new Rect(x, footer, w, 1), "line");
            float left = tall ? w : w * .49f;
            if (!tall)
                Box(_page, new Rect(x + left, y + line + 3 * u, 1, h - 2 * line - 6 * u), "line");
            float logo = tall ? 14 * u : left * .75f;
            float logoHeight = logo * TitleLogo.Aspect(_expansion);
            float logoCenter = tall ? y + line + 3.5f * u : _safe.center.y - 7.5f * u;
            var brand = Box(_page, new Rect(x + (left - logo) / 2, logoCenter - logoHeight / 2, logo, logoHeight));
            _logo = new TitleLogo(brand, _expansion);
            var signature = new VisualElement { userData = ActionId.Signature };
            signature.style.position = Position.Absolute;
            signature.style.left = signature.style.right = signature.style.top = signature.style.bottom = -Mathf.Max(8, .55f * u);
            _logo.Signature.Add(signature);

            float spacing = 5.25f * u;
            float column = tall ? left / RemakeRoles.Length : left;
            float creditTop = tall ? y + line + 7.5f * u : _safe.center.y - 1.8f * u;
            for (int i = 0; i < RemakeRoles.Length; i++)
            {
                float creditX = tall ? x + i * column : x;
                float creditY = tall ? creditTop : creditTop + i * spacing;
                var credit = Box(_page, new Rect(creditX, creditY, column, 4 * u));
                var role = RemakeRoles[i];
                AddCredit(credit, column, 0, T(role.Role, role.Traditional), "柒才 (0x7c13)");
            }

            float repoTop = creditTop + (tall ? 1 : RemakeRoles.Length) * spacing;
            var repository = Box(_page, new Rect(x, repoTop, left, 4 * u));
            float linkTop = CreditHeading(repository, left, 0, T("开源代码仓", "開源程式碼倉"));
            float linkWidth = 23.5f * u;
            var link = HitBox(repository, new Rect((left - linkWidth) / 2, linkTop - .3f * u, linkWidth, 2.4f * u), ActionId.Repository, null);
            link.style.color = (Color)MenuArt.Accent(_expansion ? MenuPalette.Rose : MenuPalette.Blue);
            Text(link, GameConstants.GithubRepoUrl, new Rect(0, 0, linkWidth - 1.6f * u, 2.4f * u), 1.04f, null, TextAnchor.MiddleCenter);
            Box(link, new Rect(linkWidth - 1.7f * u, .65f * u, 1.1f * u, 1.1f * u)).generateVisualContent += DrawExternalLink;

            float top = tall ? repoTop + spacing : y + line + u;
            float width = tall ? w : w * .5f;
            var frame = Box(_page, new Rect(x + w - width, top, width, footer - top - u));
            frame.style.overflow = Overflow.Hidden;
            frame.userData = ActionId.Roll;
            frame.pickingMode = PickingMode.Position;
            _lastRoll = (float.NaN, 0);
            _roll = Box(frame, new Rect(0, 0, width, 0));
            float row = 1.3f * u;
            foreach (var (role, traditional, names) in Credits)
                row = AddCredit(_roll, width, row, T(role, traditional), names);
            _roll.style.height = _end = row;
            _offset = progress * _end;
            _resume = Time.unscaledTime + 2;
            float buttonWidth = 8 * u;
            _keys = Text(_page, keys, new Rect(x, footer, w - buttonWidth, line), .84f, "muted");
            var toggle = HitBox(_page, new Rect(x + w - buttonWidth, footer + .22f * u, buttonWidth, line - .22f * u), ActionId.Roll);
            _toggle = Text(toggle, ToggleLabel, new Rect(0, 0, buttonWidth, line - .22f * u), 1, "gold", TextAnchor.MiddleCenter);
        }

        private static void DrawExternalLink(MeshGenerationContext context)
        {
            var p = context.painter2D;
            float size = context.visualElement.contentRect.width;
            p.strokeColor = context.visualElement.resolvedStyle.color;
            p.lineWidth = Mathf.Max(1, size * .1f);
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            p.MoveTo(new Vector2(.4f, .22f) * size);
            p.LineTo(new Vector2(.1f, .22f) * size);
            p.LineTo(new Vector2(.1f, .9f) * size);
            p.LineTo(new Vector2(.78f, .9f) * size);
            p.LineTo(new Vector2(.78f, .6f) * size);
            p.MoveTo(new Vector2(.42f, .58f) * size);
            p.LineTo(new Vector2(.9f, .1f) * size);
            p.MoveTo(new Vector2(.57f, .1f) * size);
            p.LineTo(new Vector2(.9f, .1f) * size);
            p.LineTo(new Vector2(.9f, .43f) * size);
            p.Stroke();
        }

        private float CreditHeading(VisualElement parent, float width, float row, string role)
        {
            float u = _unit;
            float side = (width - (role.Length + 1.6f) * u) / 2;
            float rule = Mathf.Min(2.5f * u, side * .8f);
            Box(parent, new Rect(side - rule, row + .8f * u, rule, 1), "line");
            Box(parent, new Rect(width - side, row + .8f * u, rule, 1), "line");
            Text(parent, role, new Rect(0, row, width, 1.6f * u), 1, "gold", TextAnchor.MiddleCenter);
            return row + 1.96f * u;
        }

        private float AddCredit(VisualElement parent, float width, float row, string role, string names)
        {
            float u = _unit;
            row = CreditHeading(parent, width, row, role);
            foreach (string name in names.Split('\n'))
            {
                Text(parent, name, new Rect(0, row, width, 1.8f * u), 1.24f, null, TextAnchor.MiddleCenter);
                row += 1.8f * u;
            }
            return row + 1.6f * u;
        }
    }
}
