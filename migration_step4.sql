-- Step 4: Add columns to purchase_items for packaging and batches
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'purchase_items' AND column_name = 'batch_id') THEN
        ALTER TABLE purchase_items ADD COLUMN batch_id INT REFERENCES product_batches(id) ON DELETE SET NULL;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'purchase_items' AND column_name = 'base_quantity') THEN
        ALTER TABLE purchase_items ADD COLUMN base_quantity NUMERIC(18, 4) NOT NULL DEFAULT 0;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'purchase_items' AND column_name = 'cost_per_base_unit') THEN
        ALTER TABLE purchase_items ADD COLUMN cost_per_base_unit NUMERIC(18, 4) NOT NULL DEFAULT 0;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'purchase_items' AND column_name = 'purchase_unit') THEN
        ALTER TABLE purchase_items ADD COLUMN purchase_unit VARCHAR(50);
    END IF;
END $$;
