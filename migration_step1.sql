-- Step 1: Ensure default unclassified category exists
INSERT INTO categories (name, description, branch_id, is_deleted, insert_date)
SELECT 'قطع غيار عامة / غير مصنف', 'تصنيف افتراضي للأصناف العامة', 1, false, NOW()
WHERE NOT EXISTS (SELECT 1 FROM categories WHERE name = 'قطع غيار عامة / غير مصنف');

-- Assign any unlinked products to this default category
UPDATE products
SET category_id = (SELECT id FROM categories WHERE name = 'قطع غيار عامة / غير مصنف' LIMIT 1)
WHERE category_id IS NULL OR category_id = 0 OR category_id NOT IN (SELECT id FROM categories WHERE NOT is_deleted);
