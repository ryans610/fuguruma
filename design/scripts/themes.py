"""五組日式主題的色票，palettes.css 和 design/ 的 SVG 都由這裡產生。顏色不含 #。"""

THEMES = {
    'shuin': dict(
        name='朱印', kana='しゅいん',
        colors=[('墨', 'すみ', '1f1e1d'), ('朱', 'しゅ', 'd9421c'), ('白練', 'しろねり', 'f3f3f1'), ('銀鼠', 'ぎんねず', 'afafb0')],
        light=dict(bg='f3f3f1', panel='ffffff', ink='1f1e1d', muted='5c5b59', line='d8d8d5', accent='b5330f', btn='1f1e1d', onbtn='ffffff', danger='8a4b00', notice='f9e4dc', nav='1f1e1d', navmuted='bdbcb9', mark='f0562c'),
        dark=dict(bg='141413', panel='201f1e', ink='f0efec', muted='aeada9', line='393836', accent='ff8a66', btn='ecebe7', onbtn='1f1e1d', danger='f0b35a', notice='43211a', nav='0c0c0b', navmuted='aeada9', mark='f0562c'),
        spines=['1f1e1d', 'd9421c', 'afafb0', '6f6e6c', 'c9a063', '8c3a24'],
        logo=dict(ink='1f1e1d', pop='f0562c', deep='d9421c', paper='f3f3f1', sub='afafb0'),
    ),
    'sakuranezu': dict(
        name='桜鼠', kana='さくらねず',
        colors=[('蘇芳', 'すおう', '9e3d3f'), ('桜色', 'さくらいろ', 'f3c6cc'), ('桜鼠', 'さくらねず', 'e9dfe5'), ('滅紫', 'けしむらさき', '594255')],
        light=dict(bg='f7f2f4', panel='ffffff', ink='2f2430', muted='6b5b69', line='e4d8de', accent='943a4a', btn='943a4a', onbtn='ffffff', danger='8a4b00', notice='f8e1e5', nav='413042', navmuted='d5c5d2', mark='f0a8b4'),
        dark=dict(bg='171218', panel='231b24', ink='f3ebf0', muted='b9a8b5', line='3e323e', accent='f0a8b4', btn='f0a8b4', onbtn='2a1520', danger='f0b35a', notice='47293a', nav='0f0b10', navmuted='b9a8b5', mark='f0a8b4'),
        spines=['9e3d3f', 'f0a8b4', '594255', 'b08fa3', 'a8bf93', '8c6a7a'],
        logo=dict(ink='413042', pop='f0a8b4', deep='9e3d3f', paper='f9f2f5', sub='b08fa3'),
    ),
    'rikyu': dict(
        name='利休', kana='りきゅう',
        colors=[('千歳緑', 'ちとせみどり', '316745'), ('抹茶色', 'まっちゃいろ', 'c5c56a'), ('利休鼠', 'りきゅうねず', '888e7e'), ('鳥の子', 'とりのこ', 'f7f4e6')],
        light=dict(bg='f4f4ea', panel='fffffa', ink='1f2a1c', muted='58614f', line='d8dac6', accent='2f6340', btn='2f6340', onbtn='ffffff', danger='a03a22', notice='e8ebc8', nav='24331f', navmuted='c0c8b0', mark='c5c56a'),
        dark=dict(bg='12170f', panel='1c2318', ink='ebeee0', muted='a9b19a', line='343e2d', accent='c5c56a', btn='c5c56a', onbtn='1a2114', danger='ff9d82', notice='333a1d', nav='0b0f09', navmuted='a9b19a', mark='c5c56a'),
        spines=['316745', 'c5c56a', '888e7e', '9c7b45', '6b8a4e', 'a8553a'],
        logo=dict(ink='24331f', pop='c5c56a', deep='316745', paper='f7f4e6', sub='888e7e'),
    ),
    'kakishibu': dict(
        name='柿渋', kana='かきしぶ',
        colors=[('憲法色', 'けんぽういろ', '543f32'), ('柿渋色', 'かきしぶいろ', '9f563a'), ('柿色', 'かきいろ', 'ed6d3d'), ('生成り', 'きなり', 'f7f4ec')],
        light=dict(bg='f6f3ec', panel='fffefa', ink='2e221b', muted='6a5a4e', line='e0d8ca', accent='93472a', btn='93472a', onbtn='ffffff', danger='9c1f2e', notice='f6e2d3', nav='3b2a20', navmuted='d3c3b3', mark='ed7f4f'),
        dark=dict(bg='17110d', panel='231a15', ink='f3ebe1', muted='b8a797', line='40322a', accent='f59a72', btn='ed7f4f', onbtn='1e130d', danger='ff8f9a', notice='452a1d', nav='0f0a07', navmuted='b8a797', mark='ed7f4f'),
        spines=['9f563a', 'ed7f4f', '543f32', 'd3a243', '7d8a6a', 'c9a88a'],
        logo=dict(ink='3b2a20', pop='ed7f4f', deep='9f563a', paper='f7f4ec', sub='c9a88a'),
    ),
    'asagi': dict(
        name='浅葱', kana='あさぎ',
        colors=[('藍鉄', 'あいてつ', '2b3a42'), ('浅葱色', 'あさぎいろ', '00a3af'), ('白群', 'びゃくぐん', '83ccd2'), ('黄蘗', 'きはだ', 'fef263')],
        light=dict(bg='f0f6f6', panel='ffffff', ink='1a282e', muted='4f6167', line='cfdddf', accent='006f78', btn='006f78', onbtn='ffffff', danger='a83232', notice='d9f0f1', nav='1f2f37', navmuted='b3c7cc', mark='4fc7d0'),
        dark=dict(bg='0d1518', panel='162126', ink='e5f0f1', muted='9bb0b5', line='2a3a40', accent='5ccbd4', btn='5ccbd4', onbtn='0b1a1d', danger='ff9a90', notice='153a40', nav='080e10', navmuted='9bb0b5', mark='4fc7d0'),
        spines=['00a3af', '83ccd2', '2b3a42', 'e0c84a', '5b8a9a', 'c97b63'],
        logo=dict(ink='1f2f37', pop='4fc7d0', deep='00808a', paper='f0f6f6', sub='83ccd2'),
    ),
}
