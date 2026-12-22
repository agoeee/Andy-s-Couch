# A page built the way Plex's is: scrolling panels the keyboard can reach, posters as links, titles under them.
rows=''
for r in range(6):
    ps=''.join(f'<div class=card><a class=poster href="#r{r}p{p}" aria-label="R{r}P{p}" style="background:hsl({r*50+p*9},50%,35%)"></a><button class=play aria-label="Play R{r}P{p}">&#9654;</button><button class=more aria-label="More R{r}P{p}">&#8942;</button><a class=t href="#r{r}p{p}">Title R{r}P{p}</a><a class=t2 href="#s{r}">Season</a></div>' for p in range(16))
    rows+=f'<section><a class=h href="#row{r}">Row {r} heading</a><div class=hub tabindex=0>{ps}</div></section>'
side=''.join(f'<a href="#m{i}">Menu {i}</a>' for i in range(8))
open('probe/page.html','w').write(f'''<!doctype html><meta charset=utf-8><title>CouchProbe</title><style>
*{{box-sizing:border-box}}body{{margin:0;background:#1f2326;color:#eee;font:15px sans-serif;height:100vh;overflow:hidden;display:grid;grid:50px 1fr/200px 1fr}}
header{{grid-column:1/3;display:flex;gap:12px;align-items:center;padding:0 12px}}nav{{overflow-y:auto;padding:8px}}nav a{{display:block;padding:10px;color:#ccc}}
main{{overflow-y:auto;scroll-behavior:smooth}}section{{padding:14px 20px}}a{{color:#eee;text-decoration:none}}.h{{font-size:20px;display:inline-block;margin-bottom:10px}}
.hub{{display:flex;gap:18px;overflow-x:auto;scroll-behavior:smooth;scrollbar-width:none}}.card{{position:relative;flex:0 0 130px}}.poster{{display:block;height:195px;border-radius:6px}}
.play,.more{{position:absolute;top:80px;left:48px;width:34px;height:34px}}.more{{top:155px;left:92px;width:28px;height:28px}}.t,.t2{{display:block;margin-top:6px;width:max-content;font-size:14px}}.t2{{margin-top:2px;color:#999;font-size:13px}}
</style><header><button>Menu</button><input aria-label=Search placeholder=Search><button>Account</button></header><nav tabindex=0>{side}</nav><main tabindex=0>{rows}</main>''')
