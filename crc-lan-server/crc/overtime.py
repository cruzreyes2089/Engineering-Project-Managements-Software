"""Overtime split for NON-EXEMPT employees from hours actually worked, per 7-day workweek.

California (common rule, Labor Code 510): per day first 8 h regular, 8-12 h at 1.5x, over 12 h at 2x;
on the 7th consecutive day worked in the workweek the first 8 h are 1.5x and anything beyond is 2x;
then regular hours above 40 in the workweek become 1.5x. Federal: only hours above 40 in the workweek are 1.5x.
Not handled: alternative workweek schedules, meal/rest premiums, holiday or contract premiums.
"""

def split_week(days, rule="CA"):
    """days: up to 7 daily hour totals (Mon..Sun order = workweek order). Returns (regular, ot15, dt20)."""
    days = [float(x or 0) for x in days]
    if rule == "None": return (sum(days), 0.0, 0.0)
    if rule == "CA":
        reg = ot = dt = 0.0
        seventh = len(days) == 7 and all(x > 0 for x in days)
        for i, h in enumerate(days):
            if seventh and i == 6: ot += min(h, 8); dt += max(h - 8, 0)
            else: reg += min(h, 8); ot += max(min(h, 12) - 8, 0); dt += max(h - 12, 0)
        if reg > 40: ot += reg - 40; reg = 40.0
        return (round(reg, 2), round(ot, 2), round(dt, 2))
    total = sum(days); return (round(min(total, 40), 2), round(max(total - 40, 0), 2), 0.0)     # Federal
