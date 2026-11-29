-- ====================================================================
-- PostgreSQL Performance Indexes for Ohda ERP (odoo_warsha_1)
-- ====================================================================

-- Product Items & Serial Tracking
CREATE INDEX IF NOT EXISTS ix_product_items_product_id ON product_items (product_id);
CREATE INDEX IF NOT EXISTS ix_product_items_status ON product_items (status);
CREATE INDEX IF NOT EXISTS ix_product_items_product_id_status ON product_items (product_id, status);
CREATE INDEX IF NOT EXISTS ix_product_items_bin_id ON product_items (bin_id);
CREATE INDEX IF NOT EXISTS ix_product_items_is_deleted ON product_items (is_deleted);

-- Batches, Allocation (FIFO/FEFO) & Expiry
CREATE INDEX IF NOT EXISTS ix_product_batches_allocation ON product_batches (product_id, quantity_remaining, expiry_date);
CREATE INDEX IF NOT EXISTS ix_product_batches_branch_product ON product_batches (branch_id, product_id, quantity_remaining);

-- Products Catalog & Barcode Scanner Lookup
CREATE INDEX IF NOT EXISTS ix_products_branch_deleted ON products (branch_id, is_deleted);
CREATE INDEX IF NOT EXISTS ix_products_barcode ON products (barcode);
CREATE INDEX IF NOT EXISTS ix_products_sku ON products (sku);
CREATE INDEX IF NOT EXISTS ix_products_category_id ON products (category_id);
CREATE INDEX IF NOT EXISTS ix_products_shelf ON products (default_shelf_location);

-- Stock Movements Ledger & Reports
CREATE INDEX IF NOT EXISTS ix_stock_movements_product_date ON stock_movements (product_id, movement_date);
CREATE INDEX IF NOT EXISTS ix_stock_movements_branch_date ON stock_movements (branch_id, movement_date);

-- Warehouse Bins & Shelf Locations
CREATE INDEX IF NOT EXISTS ix_warehouse_bins_dept_id ON warehouse_bins (department_id);
CREATE INDEX IF NOT EXISTS ix_warehouse_bins_code ON warehouse_bins (code);

-- POS Invoices & Items
CREATE INDEX IF NOT EXISTS ix_pos_invoices_branch_date ON pos_invoices (branch_id, invoice_date);
CREATE INDEX IF NOT EXISTS ix_pos_invoice_items_pos_invoice_id ON pos_invoice_items (pos_invoice_id);
