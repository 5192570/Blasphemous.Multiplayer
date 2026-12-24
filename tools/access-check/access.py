import sys, re, os, subprocess
ROOT=os.environ['BLAS_DECOMPILED']
rows=[l.rstrip('\n').split('\t') for l in open(sys.argv[1])]
cache={}
def src(ns,tn):
    outer=tn.split('/')[0]
    key=(ns,outer)
    if key in cache: return cache[key]
    d=os.path.join(ROOT,ns) if ns else ROOT
    p=os.path.join(d,outer+'.cs')
    s=open(p,encoding='utf-8',errors='replace').read() if os.path.exists(p) else None
    cache[key]=s
    return s
MOD=r'(public|private|protected|internal)'
for ns,tn,m in rows:
    s=src(ns,tn)
    if s is None:
        print('NOSRC',ns,tn,m); continue
    name=m
    kind='method'
    if m.startswith('get_') or m.startswith('set_'):
        kind=m[:3]; name=m[4:]
    if m=='.ctor':
        continue
    found=None
    if kind in('get','set'):
        # property declaration
        mm=re.search(r'^\s*((?:(?:public|private|protected|internal|static|virtual|override|abstract|new|sealed)\s+)+)[\w<>\[\],\. ]+\s+'+re.escape(name)+r'\s*\{([^\n]*)',s,re.M)
        if mm:
            mods=mm.group(1); body=mm.group(2)
            acc='public' if 'public' in mods else mods.strip()
            if kind=='set' and re.search(r'(private|protected|internal)\s+set',body): acc+=' / '+re.search(r'(private|protected|internal)\s+set',body).group(0)
            elif kind=='set' and 'set' not in body and '\n' not in body and 'get' in body and '}' in body: acc+=' (no setter in line?)'
            found=acc
        else:
            # multi-line property: find "Name\n\t{" then accessor lines
            mm=re.search(r'^\s*((?:(?:public|private|protected|internal|static|virtual|override|abstract|new|sealed)\s+)+)[\w<>\[\],\. ]+\s+'+re.escape(name)+r'\s*$\s*\{(.*?)^\t\}',s,re.M|re.S)
            if mm:
                mods=mm.group(1); body=mm.group(2)
                acc='public' if 'public' in mods else mods.strip()
                if kind=='set':
                    sm=re.search(r'(private|protected|internal)\s+set',body)
                    if sm: acc+=' / '+sm.group(0)
                found=acc
    else:
        mm=re.search(r'^\s*((?:(?:public|private|protected|internal|static|virtual|override|abstract|new|sealed|readonly|const|event)\s+)+)[\w<>\[\],\. ]+\s+'+re.escape(name)+r'\s*[\(;=]',s,re.M)
        if mm:
            mods=mm.group(1); found='public' if 'public' in mods else mods.strip()
        else:
            mm=re.search(r'^\s*((?:(?:private|static|readonly)\s+)*)[\w<>\[\],\. ]+\s+'+re.escape(name)+r'\s*[\(;=]',s,re.M)
            if mm: found='(implicit private?) '+mm.group(0).strip()[:60]
    if found is None:
        print('UNKNOWN',ns,tn,m)
    elif not found.startswith('public') or '/' in found:
        print('NONPUBLIC',ns,tn,m,'->',found)
