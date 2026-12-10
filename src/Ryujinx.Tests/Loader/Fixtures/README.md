`synthetic.zbic` contains only generated data and may be redistributed without restriction.
It exercises multiple blocks of compressed text. Its decoded size is 147,996 bytes.
To regenerate it with Python 3 and [`kinnay/zbic` 1.0.1.post1](https://pypi.org/project/zbic/1.0.1.post1/):

```python
from pathlib import Path
from random import Random
import zbic

rng = Random(27022)
unit = bytes(rng.choices(b"ABCDFGHiost", weights=(1, 2, 3, 5, 8, 13, 21, 34, 55, 89, 144), k=4096))
payload = b"".join(unit + f"Test block {i:03d}\n".encode("ascii") for i in range(36))
Path("synthetic.zbic").write_bytes(zbic.compress(payload, 3))
```
