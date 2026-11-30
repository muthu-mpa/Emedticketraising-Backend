-- One-off cleanup: give every work item of a project the project's code prefix, in one unbroken sequence.
--
-- Before: items created through a module without a project got the PRODUCT number as prefix
--         (PRD-012-006, PRD-012-007) while older items of the same project use the project prefix (USE-231).
-- After:  PRD-012-006 -> USE-232, PRD-012-007 -> USE-233 (oldest first, continuing the project's highest number).
--         Bugs (PRD-012-BUG-001) continue the project's bug series (USE-BUG-nnn). The linked bugs.bug_number follows.
--
-- NOT part of the EF migrations: run it by hand, once, after a backup.
--   1. Run STEP 1 (preview) and check old_number -> new_number.
--   2. Run STEP 2 (BEGIN ... COMMIT). If anything looks wrong, run ROLLBACK instead of COMMIT.
-- Work item ids are untouched, so every link (parent, activity log, bugs) keeps working. Old numbers that were
-- written into free-text activity notes stay as they were.

-- ===== STEP 1: preview (changes nothing) =====
WITH target AS (
    SELECT w.id, w.created_at, p.project_number AS pfx,
           (w.work_number ~ '-BUG-[0-9]+$') AS is_bug
    FROM work_items w
    JOIN projects p ON p.id = w.project_id
    WHERE COALESCE(p.project_number, '') <> ''
      AND w.work_number NOT LIKE p.project_number || '-%'
      AND EXISTS (
          SELECT 1 FROM products pr
          WHERE pr.project_id = p.id
            AND w.work_number LIKE pr.product_number || '-%'
            AND substring(w.work_number FROM length(pr.product_number) + 2) ~ '^(BUG-)?[0-9]+$')
),
ranked AS (
    SELECT t.*, ROW_NUMBER() OVER (PARTITION BY t.pfx, t.is_bug ORDER BY t.created_at, t.id) AS rn
    FROM target t
),
maxes AS (
    SELECT s.pfx, s.is_bug,
           COALESCE((SELECT MAX(substring(x.work_number FROM '([0-9]+)$')::int)
                     FROM work_items x
                     WHERE x.work_number ~ ('^' || s.pfx || CASE WHEN s.is_bug THEN '-BUG-' ELSE '-' END || '[0-9]+$')), 0) AS mx
    FROM (SELECT DISTINCT pfx, is_bug FROM target) s
)
SELECT w.id, w.work_number AS old_number,
       r.pfx || CASE WHEN r.is_bug THEN '-BUG-' ELSE '-' END || lpad((m.mx + r.rn)::text, 3, '0') AS new_number,
       w.title, w.created_at
FROM ranked r
JOIN maxes m ON m.pfx = r.pfx AND m.is_bug = r.is_bug
JOIN work_items w ON w.id = r.id
ORDER BY r.pfx, r.is_bug, r.rn;

-- ===== STEP 2: apply =====
BEGIN;

WITH target AS (
    SELECT w.id, w.created_at, p.project_number AS pfx,
           (w.work_number ~ '-BUG-[0-9]+$') AS is_bug
    FROM work_items w
    JOIN projects p ON p.id = w.project_id
    WHERE COALESCE(p.project_number, '') <> ''
      AND w.work_number NOT LIKE p.project_number || '-%'
      AND EXISTS (
          SELECT 1 FROM products pr
          WHERE pr.project_id = p.id
            AND w.work_number LIKE pr.product_number || '-%'
            AND substring(w.work_number FROM length(pr.product_number) + 2) ~ '^(BUG-)?[0-9]+$')
),
ranked AS (
    SELECT t.*, ROW_NUMBER() OVER (PARTITION BY t.pfx, t.is_bug ORDER BY t.created_at, t.id) AS rn
    FROM target t
),
maxes AS (
    SELECT s.pfx, s.is_bug,
           COALESCE((SELECT MAX(substring(x.work_number FROM '([0-9]+)$')::int)
                     FROM work_items x
                     WHERE x.work_number ~ ('^' || s.pfx || CASE WHEN s.is_bug THEN '-BUG-' ELSE '-' END || '[0-9]+$')), 0) AS mx
    FROM (SELECT DISTINCT pfx, is_bug FROM target) s
),
renamed AS (
    SELECT r.id, w.work_number AS old_number,
           r.pfx || CASE WHEN r.is_bug THEN '-BUG-' ELSE '-' END || lpad((m.mx + r.rn)::text, 3, '0') AS new_number
    FROM ranked r
    JOIN maxes m ON m.pfx = r.pfx AND m.is_bug = r.is_bug
    JOIN work_items w ON w.id = r.id
),
bug_rows AS (
    UPDATE bugs b
    SET bug_number = rn.new_number
    FROM renamed rn
    WHERE b.work_item_id = rn.id
      AND b.bug_number = rn.old_number
      AND NOT EXISTS (SELECT 1 FROM bugs b2 WHERE b2.bug_number = rn.new_number)
    RETURNING b.id
)
UPDATE work_items w
SET work_number = rn.new_number
FROM renamed rn
WHERE w.id = rn.id;

-- check, then COMMIT (or ROLLBACK):
SELECT work_number, title, created_at FROM work_items
WHERE project_id IN (SELECT project_id FROM products WHERE product_number = 'PRD-012')
ORDER BY created_at DESC LIMIT 15;

COMMIT;
-- ROLLBACK;
