import dnfile, sys, re, os, collections
dll=sys.argv[1]
d=dnfile.dnPE(dll)
t=d.net.mdtables
# Resolve TypeRef names
def tref_name(tr):
    ns=str(tr.TypeNamespace); n=str(tr.TypeName)
    # nested: resolution scope is another TypeRef
    rs=tr.ResolutionScope
    scope=None
    try:
        if rs.table is not None and rs.table.name=='TypeRef':
            outer=tref_name(rs.row)
            return outer[0], outer[1]+'/'+n, outer[2]
        if rs.table is not None and rs.table.name=='AssemblyRef':
            scope=str(rs.row.Name)
    except Exception as e:
        pass
    return ns,n,scope
out=collections.OrderedDict()
for mr in t.MemberRef:
    cls=mr.Class
    try:
        if cls.table.name!='TypeRef': continue
        ns,n,scope=tref_name(cls.row)
    except Exception as e:
        continue
    if scope not in ('Assembly-CSharp',): continue
    out[(ns,n,str(mr.Name))]=1
for k in out: print('\t'.join(k))
