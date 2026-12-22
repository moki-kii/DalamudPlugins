import csv, gzip, json, sys
from pathlib import Path
root = Path(__file__).resolve().parent
src = Path(sys.argv[1])
def names(language):
    with (src/language).open(encoding="utf-8-sig",newline="") as f:
        if language=="cn": next(f)
        return {r["#"]: r for r in csv.DictReader(f) if r["#"].isdigit() and r["Name"] and r["EquipSlotCategory"]!="0"}
wiki=json.load(gzip.open(root.parent/"WeiyueSearch/Data/item-wiki.json.gz"))["Sources"]
en,ja,cn=map(names,["en","ja","cn"])
def sources(i):
    rows = wiki.get(i,[])
    rows = sorted(rows,key=lambda r: (r["Kind"]=="vendor",not r.get("Location")))
    return " / ".join(dict.fromkeys(" ".join(filter(None,[r.get(k) for k in ("Location","Title","Detail")])) for r in rows[:3]))
with gzip.open(root/"gear.gz","wt",encoding="utf8") as f:
    for i in sorted(en.keys() | cn.keys(),key=int):
        row=[i,*(d.get(i,{}).get("Name","") for d in (cn,en,ja)), sources(i),cn.get(i,en.get(i))["EquipSlotCategory"]]
        f.write("\t".join(x.replace("\n"," ").replace("\t"," ") for x in row)+"\n")
        if row[2] in ["Frontier Ribbon","Songbird Jacket"] or row[3]=="ホロス・ボトム": print(row)
print(len(en),len(cn))
def dye_table(language):
    with (src/language).open(encoding="utf-8-sig",newline="") as f:
        if language=="cn": next(f)
        return {r["#"]:r["Name"] for r in csv.DictReader(f) if r["ItemUICategory"]=="55" and r["Name"]}
e,j,c=map(dye_table,["en","ja","cn"])
dyes={"Undyed":"未染色","デフォルト色":"未染色"}
for i,n in c.items():
    if i not in e or i not in j:continue
    for key in (e[i],e[i].removesuffix(" Dye"),j[i],j[i].removeprefix("カララント:").removeprefix("カララント：")):
        dyes[key]=n.removeprefix("染剂：").removeprefix("染剂:")
(root/"dyes.json").write_text(json.dumps(dyes,ensure_ascii=False,indent=2),encoding="utf8")

def sheet(table, lang, field):
    with (src/(table+lang)).open(encoding="utf-8-sig",newline="") as f:
        if lang=="cn": next(f)
        if table=="Stain" and lang=="cn":
            return {r[0]:r[7] for r in csv.reader(f) if r[0].isdigit() and r[7]}
        return {r["#"]: r[field] for r in csv.DictReader(f) if r["#"].isdigit() and r[field]}
extras=[]
for table,field in [("Ornament","Singular"),("Glasses","Name")]:
    en,ja,cn=[sheet(table,l,field) for l in ("en","ja","cn")]
    extras.extend([[n,en.get(i,""),ja.get(i,""),table] for i,n in cn.items()])
(root/"accessories.json").write_text(json.dumps(extras,ensure_ascii=False),encoding="utf8")
en,ja,cn=[sheet("Stain",l,"" if l=="cn" else "Name") for l in ("en","ja","cn")]
for i,n in cn.items():
    for name in (en.get(i),ja.get(i),n):
        if name: dyes[name]=n if i!="0" else "未染色"
dyes.update({"不可染色":"不可染色","未染色":"未染色","Undyeable":"不可染色","Dyeable: No":"不可染色","染色不可":"不可染色"})
(root/"dyes.json").write_text(json.dumps(dyes,ensure_ascii=False,indent=2),encoding="utf8")
print(len(extras),len(cn))
