-- Step 2 & Step 3 Database Migration

-- 1. Create product_batches table
CREATE TABLE IF NOT EXISTS product_batches (
    id SERIAL PRIMARY KEY,
    branch_id INT,
    product_id INT NOT NULL REFERENCES products(id) ON DELETE CASCADE,
    purchase_item_id INT,
    batch_code VARCHAR(100) NOT NULL,
    received_date TIMESTAMP WITHOUT TIME ZONE NOT NULL DEFAULT NOW(),
    expiry_date TIMESTAMP WITHOUT TIME ZONE,
    cost_per_base_unit NUMERIC(18, 4) NOT NULL DEFAULT 0,
    quantity_received NUMERIC(18, 4) NOT NULL DEFAULT 0,
    quantity_remaining NUMERIC(18, 4) NOT NULL DEFAULT 0,
    shelf_location VARCHAR(100),
    notes TEXT,
    insert_user_code TEXT,
    insert_date TIMESTAMP WITHOUT TIME ZONE DEFAULT NOW(),
    update_user_code TEXT,
    last_update TIMESTAMP WITHOUT TIME ZONE,
    is_deleted BOOLEAN NOT NULL DEFAULT FALSE,
    delete_user_code TEXT,
    delete_date TIMESTAMP WITHOUT TIME ZONE
);

CREATE INDEX IF NOT EXISTS ix_product_batches_product_id ON product_batches(product_id);
CREATE INDEX IF NOT EXISTS ix_product_batches_batch_code ON product_batches(batch_code);

-- 2. Create product_packages table
CREATE TABLE IF NOT EXISTS product_packages (
    id SERIAL PRIMARY KEY,
    branch_id INT,
    product_id INT NOT NULL REFERENCES products(id) ON DELETE CASCADE,
    name VARCHAR(150) NOT NULL,
    multiplier NUMERIC(18, 4) NOT NULL DEFAULT 1,
    barcode VARCHAR(100),
    sale_price NUMERIC(18, 4),
    insert_user_code TEXT,
    insert_date TIMESTAMP WITHOUT TIME ZONE DEFAULT NOW(),
    update_user_code TEXT,
    last_update TIMESTAMP WITHOUT TIME ZONE,
    is_deleted BOOLEAN NOT NULL DEFAULT FALSE,
    delete_user_code TEXT,
    delete_date TIMESTAMP WITHOUT TIME ZONE
);

CREATE INDEX IF NOT EXISTS ix_product_packages_product_id ON product_packages(product_id);

-- 3. Add columns to products table if missing
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'products' AND column_name = 'is_measurable') THEN
        ALTER TABLE products ADD COLUMN is_measurable BOOLEAN NOT NULL DEFAULT FALSE;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'products' AND column_name = 'track_serial_numbers') THEN
        ALTER TABLE products ADD COLUMN track_serial_numbers BOOLEAN NOT NULL DEFAULT FALSE;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'products' AND column_name = 'has_expiry_date') THEN
        ALTER TABLE products ADD COLUMN has_expiry_date BOOLEAN NOT NULL DEFAULT FALSE;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'products' AND column_name = 'default_shelf_location') THEN
        ALTER TABLE products ADD COLUMN default_shelf_location VARCHAR(100);
    END IF;
END $$;

-- 4. Add columns to stock_movements table if missing
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'stock_movements' AND column_name = 'batch_id') THEN
        ALTER TABLE stock_movements ADD COLUMN batch_id INT REFERENCES product_batches(id) ON DELETE SET NULL;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'stock_movements' AND column_name = 'document_id') THEN
        ALTER TABLE stock_movements ADD COLUMN document_id INT;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'stock_movements' AND column_name = 'document_type') THEN
        ALTER TABLE stock_movements ADD COLUMN document_type VARCHAR(50);
    END IF;
END $$;

-- 5. One-time Opening balance migration for existing products with stock
DO $$
DECLARE
    r RECORD;
    new_batch_id INT;
BEGIN
    FOR r IN SELECT id, branch_id, sku, current_quantity, purchase_price, unit_price FROM products WHERE NOT is_deleted LOOP
        -- Only create opening batch if none exists yet for this product
        IF NOT EXISTS (SELECT 1 FROM product_batches WHERE product_id = r.id AND is_deleted = false) THEN
            INSERT INTO product_batches (
                branch_id, product_id, batch_code, received_date, cost_per_base_unit,
                quantity_received, quantity_remaining, shelf_location, notes, is_deleted, insert_date
            ) VALUES (
                r.branch_id, r.id, r.sku || '-OPENING', NOW(), COALESCE(r.purchase_price, 0),
                COALESCE(r.current_quantity, 0), COALESCE(r.current_quantity, 0),
                'الرف الرئيسي', 'رصيد افتتاحي ترحيلي للنظام', false, NOW()
            ) RETURNING id INTO new_batch_id;

            -- If quantity > 0, log opening stock movement if not already logged
            IF COALESCE(r.current_quantity, 0) > 0 AND NOT EXISTS (SELECT 1 FROM stock_movements WHERE product_id = r.id AND movement_type = 7) THEN
                INSERT INTO stock_movements (
                    branch_id, product_id, batch_id, movement_type, quantity, quantity_before, quantity_after,
                    cost_price, unit_price, reference, movement_date, user_name, is_deleted, insert_date
                ) VALUES (
                    r.branch_id, r.id, new_batch_id, 7, r.current_quantity, 0, r.current_quantity,
                    r.purchase_price, r.unit_price, 'رصيد افتتاحي للنظام', NOW(), 'SystemMigration', false, NOW()
                );
            END IF;
        END IF;
    END LOOP;
END $$;
