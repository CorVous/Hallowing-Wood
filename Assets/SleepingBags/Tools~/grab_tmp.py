"""Copy every new *.tmp that appears in ~/Downloads (the browser pane writes a download there, then deletes it)
into ../dl/tmp_<n>.zip once its size has stopped growing. Runs until killed."""
import os, time, shutil, glob
D = os.path.expanduser('~/Downloads'); OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'dl')
seen = set(glob.glob(os.path.join(D, '*.tmp'))); n = 0; sizes = {}
while True:
    for f in glob.glob(os.path.join(D, '*.tmp')):
        if f in seen: continue
        try:
            s = os.path.getsize(f)
            if s > 0 and sizes.get(f) != s:
                dst = os.path.join(OUT, os.path.basename(f) + '.zip'); shutil.copyfile(f, dst); print('copied', f, s, flush=True)
            sizes[f] = s
        except OSError: pass
    time.sleep(0.03)
