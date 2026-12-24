import dnfile, sys, re, os
ROOT=os.environ['BLAS_DECOMPILED']
d=dnfile.dnPE(sys.argv[1]); t=d.net.mdtables
def chain(tr):
    rs=tr.ResolutionScope
    if rs.table is not None and rs.table.name=='TypeRef':
        ns,names,scope=chain(rs.row); return ns,names+[str(tr.TypeName)],scope
    scope=str(rs.row.Name) if rs.table is not None and rs.table.name=='AssemblyRef' else None
    return str(tr.TypeNamespace),[str(tr.TypeName)],scope
bad=0
for tr in t.TypeRef:
    ns,names,scope=chain(tr)
    if scope!='Assembly-CSharp': continue
    p=os.path.join(ROOT,ns,names[0].split('`')[0]+'.cs') if ns else os.path.join(ROOT,names[0].split('`')[0]+'.cs')
    if not os.path.exists(p): print('NOSRC-TYPE',ns,'/'.join(names)); continue
    s=open(p,encoding='utf-8',errors='replace').read()
    for n in names:
        base=n.split('`')[0]
        m=re.search(r'^\s*((?:(?:public|private|protected|internal|static|abstract|sealed|partial|new)\s+)*)(?:class|struct|enum|interface|delegate\s+[\w<>\.\[\]]+)\s+'+re.escape(base)+r'\b',s,re.M)
        if not m: print('UNKNOWN-TYPE',ns,'/'.join(names)); break
        if 'public' not in m.group(1): print('NONPUBLIC-TYPE',ns,'/'.join(names),'->',m.group(1).strip() or '(default)'); bad+=1; break
