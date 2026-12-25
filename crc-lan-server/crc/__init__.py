APP_NAME = "The Mex Pipe"          # default; an administrator can change it in Settings > Company


def number(v=0.0):
    """float() for anything a person typed: raises ValueError for text, lists, "nan" and "infinity", which would spoil every total."""
    try: n = float(v)
    except TypeError: raise ValueError("not a number")
    if n != n or n in (float("inf"), float("-inf")): raise ValueError("not a number")
    return n
