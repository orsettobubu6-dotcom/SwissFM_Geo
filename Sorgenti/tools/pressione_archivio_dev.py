#!/usr/bin/env python3
"""Advisory filesystem inventory; no SQLite connection or archive changes."""
import argparse,json,pathlib,shutil,stat,sys
sys.dont_write_bytecode = True

def inventory(path,minimum_free_mib,maximum_wal_mib):
    if any(type(n) is not int or not 1<=n<=1048576 for n in (minimum_free_mib,maximum_wal_mib)):raise ValueError('thresholds must be integer MiB in [1,1048576]')
    p=pathlib.Path(path)
    if p.is_symlink() or not p.is_file():raise ValueError('regular database file required')
    p=p.resolve();sizes={};issues=[]
    for suffix,label in (('','database'),('-wal','wal'),('-shm','shm'),('-journal','rollback_journal')):
        f=p.with_name(p.name+suffix)
        try:s=f.lstat()
        except FileNotFoundError:
            if not suffix:raise
            sizes[label]=0;continue
        if not stat.S_ISREG(s.st_mode):raise ValueError('non-regular archive component')
        sizes[label]=s.st_size
    disk=shutil.disk_usage(p.parent)
    if disk.free<minimum_free_mib*1048576:issues.append('LOW_FREE_SPACE')
    if sizes['wal']>=maximum_wal_mib*1048576:issues.append('LARGE_WAL')
    return dict(scope='advisory point-in-time filesystem observations; no reserve or consistency guarantee',sizes_bytes=sizes,total_observed_bytes=sum(sizes.values()),filesystem_free_bytes=disk.free,filesystem_total_bytes=disk.total,minimum_free_mib=minimum_free_mib,maximum_wal_mib=maximum_wal_mib,warnings=issues,status='PRESSURE_OBSERVED' if issues else 'NO_THRESHOLD_EXCEEDED_OBSERVED')

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('database');p.add_argument('--minimum-free-mib',type=int,required=True);p.add_argument('--maximum-wal-mib',type=int,required=True);a=p.parse_args()
    try:r=inventory(a.database,a.minimum_free_mib,a.maximum_wal_mib)
    except (ValueError,OSError) as e:p.error(str(e))
    print(json.dumps(r,indent=2));return 2 if r['warnings'] else 0
if __name__=='__main__':sys.exit(main())
