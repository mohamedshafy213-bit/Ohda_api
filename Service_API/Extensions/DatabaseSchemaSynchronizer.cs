using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Service_API.Extensions;

public static class DatabaseSchemaSynchronizer
{
    public static async Task EnsureSchemaAsync(RepositoryContext context)
    {
        if (context.Database.IsNpgsql())
        {
            await EnsurePostgresSchemaAsync(context);
            await AutoSyncAllEntitiesAsync(context);
        }
        else if (context.Database.IsSqlServer())
        {
            await EnsureSqlServerSchemaAsync(context);
            await AutoSyncAllEntitiesAsync(context);
        }
    }

    private static async Task ExecuteSqlSafeAsync(RepositoryContext context, string sql, string description)
    {
        try
        {
            await context.Database.ExecuteSqlRawAsync(sql);
        }
        catch (Exception ex)
        {
            // Log informative warning and continue - never allow one failure to block other tables or columns
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"[Schema Sync Warning] ({description}): {ex.Message}");
            Console.ResetColor();
        }
    }

    private static async Task EnsurePostgresSchemaAsync(RepositoryContext context)
    {
        Console.WriteLine("[DatabaseSchemaSynchronizer] Synchronizing PostgreSQL schema...");

        // 1. Rename legacy columns safely (only if legacy column exists in information_schema)
        await ExecuteSqlSafeAsync(context, @"
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'employees' AND column_name = 'basic_salary') THEN
                    ALTER TABLE employees RENAME COLUMN basic_salary TO base_salary;
                END IF;
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'payrolls' AND column_name = 'basic_salary') THEN
                    ALTER TABLE payrolls RENAME COLUMN basic_salary TO base_salary;
                END IF;
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'suppliers' AND column_name = 'name') 
                   AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'suppliers' AND column_name = 'company_name') THEN
                    ALTER TABLE suppliers RENAME COLUMN name TO company_name;
                END IF;
            END $$;", "Safe column renames");

        // 2. Ensure legacy constraints on lookups do not block inserts
        await ExecuteSqlSafeAsync(context, @"
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'lookup_types' AND column_name = 'name') THEN
                    ALTER TABLE lookup_types ALTER COLUMN name DROP NOT NULL;
                    ALTER TABLE lookup_types ALTER COLUMN name SET DEFAULT '';
                END IF;
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'lookup_values' AND column_name = 'name') THEN
                    ALTER TABLE lookup_values ALTER COLUMN name DROP NOT NULL;
                    ALTER TABLE lookup_values ALTER COLUMN name SET DEFAULT '';
                END IF;
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'lookup_values' AND column_name = 'label') THEN
                    ALTER TABLE lookup_values ALTER COLUMN label DROP NOT NULL;
                    ALTER TABLE lookup_values ALTER COLUMN label SET DEFAULT '';
                END IF;
            END $$;", "Ensure lookup nullability constraints");

        // 2. Ensure all tables exist (one by one)
        var tables = new Dictionary<string, string>
        {
            ["financial_accounts"] = @"
                CREATE TABLE IF NOT EXISTS financial_accounts (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    name varchar(150) NOT NULL,
                    account_type integer NOT NULL DEFAULT 1,
                    account_number varchar(100),
                    current_balance numeric(18,2) NOT NULL DEFAULT 0,
                    is_active boolean NOT NULL DEFAULT true,
                    notes varchar(500),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["financial_transactions"] = @"
                CREATE TABLE IF NOT EXISTS financial_transactions (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    account_id integer NOT NULL,
                    transaction_type integer NOT NULL,
                    amount numeric(18,2) NOT NULL DEFAULT 0,
                    balance_before numeric(18,2) NOT NULL DEFAULT 0,
                    balance_after numeric(18,2) NOT NULL DEFAULT 0,
                    transaction_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    reference varchar(100),
                    job_card_id integer,
                    expense_id integer,
                    purchase_id integer,
                    product_return_id integer,
                    notes text,
                    user_id bigint,
                    user_name text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["daily_closings"] = @"
                CREATE TABLE IF NOT EXISTS daily_closings (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    closing_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    account_id integer NOT NULL DEFAULT 1,
                    status integer NOT NULL DEFAULT 1,
                    opened_at timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    opened_by_user_id bigint,
                    opened_by_user_name varchar(100),
                    opening_balance numeric(18,2) NOT NULL DEFAULT 0,
                    total_cash_in numeric(18,2) NOT NULL DEFAULT 0,
                    total_cash_out numeric(18,2) NOT NULL DEFAULT 0,
                    expected_cash numeric(18,2) NOT NULL DEFAULT 0,
                    actual_cash numeric(18,2) NOT NULL DEFAULT 0,
                    difference numeric(18,2) NOT NULL DEFAULT 0,
                    closed_at timestamp without time zone,
                    notes varchar(500),
                    closing_notes varchar(500),
                    closed_by_user_id bigint,
                    closed_by_user_name varchar(100),
                    is_settled boolean NOT NULL DEFAULT true,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["month_closings"] = @"
                CREATE TABLE IF NOT EXISTS month_closings (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    month integer NOT NULL,
                    year integer NOT NULL,
                    total_invoiced numeric(18,2) DEFAULT 0,
                    total_collected numeric(18,2) DEFAULT 0,
                    total_unpaid numeric(18,2) DEFAULT 0,
                    total_cash_in numeric(18,2) DEFAULT 0,
                    total_cash_out numeric(18,2) DEFAULT 0,
                    total_purchases numeric(18,2) DEFAULT 0,
                    total_supplier_returns numeric(18,2) DEFAULT 0,
                    total_client_returns numeric(18,2) DEFAULT 0,
                    total_client_receivables numeric(18,2) DEFAULT 0,
                    total_supplier_payables numeric(18,2) DEFAULT 0,
                    total_expenses numeric(18,2) DEFAULT 0,
                    net_profit numeric(18,2) DEFAULT 0,
                    estimated_parts_cost numeric(18,2) DEFAULT 0,
                    estimated_gross_profit numeric(18,2) DEFAULT 0,
                    stock_value_at_closing numeric(18,2) DEFAULT 0,
                    unpaid_jobs_count integer DEFAULT 0,
                    is_locked boolean DEFAULT true,
                    closed_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    closed_by_user_id bigint,
                    closed_by_user_name text,
                    reopened_at timestamp without time zone,
                    reopened_by_user_name text,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["clients"] = @"
                CREATE TABLE IF NOT EXISTS clients (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    name varchar(150) NOT NULL,
                    phone varchar(50) NOT NULL,
                    second_phone varchar(50),
                    email varchar(100),
                    national_id varchar(50),
                    car_plate varchar(50),
                    car_model varchar(100),
                    address varchar(255),
                    notes text,
                    type integer NOT NULL DEFAULT 1,
                    credit_limit numeric(18,2),
                    source_lookup_id integer,
                    preferred_contact_method varchar(50) DEFAULT 'phone',
                    accepts_messages boolean DEFAULT true,
                    current_balance numeric(18,2) NOT NULL DEFAULT 0,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["vehicles"] = @"
                CREATE TABLE IF NOT EXISTS vehicles (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    client_id integer NOT NULL,
                    plate_number varchar(50) NOT NULL,
                    brand varchar(100) NOT NULL,
                    brand_lookup_id integer,
                    model varchar(100) NOT NULL,
                    year integer,
                    color varchar(50),
                    color_lookup_id integer,
                    vin varchar(100),
                    current_mileage integer DEFAULT 0,
                    fuel_type varchar(50),
                    fuel_type_lookup_id integer,
                    notes text,
                    is_active boolean DEFAULT true,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["client_payments"] = @"
                CREATE TABLE IF NOT EXISTS client_payments (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    client_id integer NOT NULL,
                    job_card_id integer,
                    payment_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    amount numeric(18,2) NOT NULL DEFAULT 0,
                    payment_method integer NOT NULL DEFAULT 1,
                    financial_account_id integer,
                    reference varchar(100),
                    notes varchar(500),
                    created_by_user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["job_card_payments"] = @"
                CREATE TABLE IF NOT EXISTS job_card_payments (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    job_card_id integer NOT NULL,
                    payment_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    amount numeric(18,2) NOT NULL DEFAULT 0,
                    payment_method integer NOT NULL DEFAULT 1,
                    financial_account_id integer,
                    reference varchar(100),
                    notes varchar(500),
                    user_id bigint,
                    user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["supplier_payments"] = @"
                CREATE TABLE IF NOT EXISTS supplier_payments (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    supplier_id integer NOT NULL,
                    purchase_id integer,
                    payment_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    amount numeric(18,2) NOT NULL DEFAULT 0,
                    payment_method integer NOT NULL DEFAULT 1,
                    financial_account_id integer,
                    reference varchar(100),
                    notes varchar(500),
                    created_by_user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["product_returns"] = @"
                CREATE TABLE IF NOT EXISTS product_returns (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    return_type integer NOT NULL DEFAULT 1,
                    return_number varchar(50) NOT NULL DEFAULT '',
                    return_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    supplier_id integer,
                    client_id integer,
                    original_purchase_id integer,
                    original_job_card_id integer,
                    total_amount numeric(18,2) NOT NULL DEFAULT 0,
                    total_cost_value numeric(18,2) NOT NULL DEFAULT 0,
                    refund_method integer NOT NULL DEFAULT 1,
                    financial_account_id integer,
                    reason text,
                    notes text,
                    created_by_user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["product_return_items"] = @"
                CREATE TABLE IF NOT EXISTS product_return_items (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    product_return_id integer NOT NULL,
                    product_id integer NOT NULL,
                    quantity numeric(18,2) NOT NULL DEFAULT 0,
                    unit_price numeric(18,2) NOT NULL DEFAULT 0,
                    cost_price numeric(18,2) NOT NULL DEFAULT 0,
                    total_price numeric(18,2) NOT NULL DEFAULT 0,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["bays"] = @"
                CREATE TABLE IF NOT EXISTS bays (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    name varchar(100) NOT NULL,
                    bay_type_lookup_id integer,
                    is_active boolean NOT NULL DEFAULT true,
                    sort_order integer NOT NULL DEFAULT 1,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["bookings"] = @"
                CREATE TABLE IF NOT EXISTS bookings (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    booking_number varchar(50) NOT NULL,
                    client_id integer NOT NULL,
                    vehicle_id integer,
                    bay_id integer NOT NULL,
                    technician_employee_id integer,
                    booking_date timestamp without time zone NOT NULL,
                    start_time interval NOT NULL,
                    end_time interval NOT NULL,
                    duration_minutes integer NOT NULL DEFAULT 30,
                    status integer NOT NULL DEFAULT 1,
                    source integer NOT NULL DEFAULT 1,
                    service_type text,
                    job_card_id integer,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["booking_services"] = @"
                CREATE TABLE IF NOT EXISTS booking_services (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    booking_id integer NOT NULL,
                    workshop_service_id integer NOT NULL,
                    price numeric(18,2) NOT NULL DEFAULT 0,
                    estimated_duration_minutes integer NOT NULL DEFAULT 30,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["service_reminders"] = @"
                CREATE TABLE IF NOT EXISTS service_reminders (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    client_id integer NOT NULL,
                    vehicle_id integer NOT NULL,
                    workshop_service_id integer NOT NULL,
                    due_date timestamp without time zone NOT NULL,
                    due_mileage integer,
                    status integer NOT NULL DEFAULT 1,
                    contact_outcome_lookup_id integer,
                    contacted_at timestamp without time zone,
                    contact_notes varchar(500),
                    converted_to_booking_id integer,
                    source_job_card_id integer,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["estimates"] = @"
                CREATE TABLE IF NOT EXISTS estimates (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    estimate_number varchar(50) NOT NULL,
                    client_id integer NOT NULL,
                    vehicle_id integer,
                    status integer NOT NULL DEFAULT 1,
                    valid_until timestamp without time zone,
                    sub_total numeric(18,2) NOT NULL DEFAULT 0,
                    discount numeric(18,2) NOT NULL DEFAULT 0,
                    tax numeric(18,2) NOT NULL DEFAULT 0,
                    total_amount numeric(18,2) NOT NULL DEFAULT 0,
                    notes text,
                    reject_reason text,
                    converted_to_job_card_id integer,
                    user_id bigint,
                    user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["estimate_services"] = @"
                CREATE TABLE IF NOT EXISTS estimate_services (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    estimate_id integer NOT NULL,
                    workshop_service_id integer,
                    service_name varchar(150) NOT NULL,
                    category varchar(100) DEFAULT 'ميكانيكا',
                    price numeric(18,2) NOT NULL DEFAULT 0,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["estimate_products"] = @"
                CREATE TABLE IF NOT EXISTS estimate_products (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    estimate_id integer NOT NULL,
                    product_id integer,
                    product_name varchar(150) NOT NULL,
                    product_sku varchar(100),
                    unit varchar(50) DEFAULT 'قطعة',
                    quantity numeric(18,2) NOT NULL DEFAULT 1,
                    unit_price numeric(18,2) NOT NULL DEFAULT 0,
                    cost_price numeric(18,2) NOT NULL DEFAULT 0,
                    total_price numeric(18,2) NOT NULL DEFAULT 0,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["employees"] = @"
                CREATE TABLE IF NOT EXISTS employees (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    name varchar(150) NOT NULL,
                    phone varchar(50),
                    job_title varchar(100) NOT NULL DEFAULT 'فني صيانة',
                    hire_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    base_salary numeric(18,2) NOT NULL DEFAULT 0,
                    commission_rate numeric(18,2) NOT NULL DEFAULT 0,
                    is_active boolean NOT NULL DEFAULT true,
                    national_id varchar(50),
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["employee_attendances"] = @"
                CREATE TABLE IF NOT EXISTS employee_attendances (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    employee_id integer NOT NULL,
                    attendance_date timestamp without time zone NOT NULL,
                    status integer NOT NULL DEFAULT 1,
                    check_in_time varchar(20),
                    check_out_time varchar(20),
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["payrolls"] = @"
                CREATE TABLE IF NOT EXISTS payrolls (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    employee_id integer NOT NULL,
                    month integer NOT NULL,
                    year integer NOT NULL,
                    base_salary numeric(18,2) NOT NULL DEFAULT 0,
                    bonus_amount numeric(18,2) NOT NULL DEFAULT 0,
                    commission_amount numeric(18,2) NOT NULL DEFAULT 0,
                    deductions_amount numeric(18,2) NOT NULL DEFAULT 0,
                    advances_amount numeric(18,2) NOT NULL DEFAULT 0,
                    net_salary numeric(18,2) NOT NULL DEFAULT 0,
                    is_paid boolean NOT NULL DEFAULT false,
                    payment_method integer NOT NULL DEFAULT 1,
                    payment_date timestamp without time zone,
                    expense_id integer,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["lookup_types"] = @"
                CREATE TABLE IF NOT EXISTS lookup_types (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    code varchar(100) NOT NULL,
                    name_ar varchar(150) NOT NULL,
                    name_en varchar(150) NOT NULL,
                    description varchar(300),
                    is_system boolean DEFAULT true,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["lookup_values"] = @"
                CREATE TABLE IF NOT EXISTS lookup_values (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    lookup_type_id integer NOT NULL,
                    value varchar(100) NOT NULL,
                    label_ar varchar(150) NOT NULL DEFAULT '',
                    label_en varchar(150),
                    color_code varchar(20),
                    sort_order integer DEFAULT 0,
                    is_active boolean DEFAULT true,
                    is_default boolean DEFAULT false,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["client_tags"] = @"
                CREATE TABLE IF NOT EXISTS client_tags (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    client_id integer NOT NULL,
                    tag_lookup_value_id integer NOT NULL DEFAULT 1,
                    tag_name varchar(50),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["working_hours_configs"] = @"
                CREATE TABLE IF NOT EXISTS working_hours_configs (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    day_of_week integer NOT NULL,
                    day_name varchar(50) NOT NULL DEFAULT '',
                    is_working_day boolean NOT NULL DEFAULT true,
                    open_time interval NOT NULL DEFAULT '09:00:00',
                    close_time interval NOT NULL DEFAULT '21:00:00',
                    lunch_break_start interval,
                    lunch_break_end interval,
                    slot_duration_minutes integer NOT NULL DEFAULT 30,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["holiday_dates"] = @"
                CREATE TABLE IF NOT EXISTS holiday_dates (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    holiday_date timestamp without time zone NOT NULL,
                    name varchar(200) NOT NULL DEFAULT '',
                    is_recurring boolean NOT NULL DEFAULT false,
                    notes varchar(500),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["follow_up_tasks"] = @"
                CREATE TABLE IF NOT EXISTS follow_up_tasks (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    client_id integer NOT NULL,
                    job_card_id integer,
                    title varchar(200) NOT NULL DEFAULT '',
                    due_date timestamp without time zone NOT NULL,
                    assigned_user_id bigint,
                    status integer NOT NULL DEFAULT 1,
                    notes text,
                    completed_at timestamp without time zone,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["outbox_events"] = @"
                CREATE TABLE IF NOT EXISTS outbox_events (
                    id serial PRIMARY KEY,
                    event_type varchar(100) NOT NULL,
                    payload text NOT NULL,
                    created_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    processed_at timestamp without time zone,
                    is_processed boolean DEFAULT false,
                    retry_count integer DEFAULT 0,
                    error_message text
                );",

            ["job_cards"] = @"
                CREATE TABLE IF NOT EXISTS job_cards (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    job_number varchar(50) NOT NULL,
                    client_id integer,
                    vehicle_id integer,
                    customer_name varchar(150),
                    customer_phone varchar(50),
                    car_plate varchar(50),
                    car_model varchar(100),
                    odometer integer,
                    status integer NOT NULL DEFAULT 1,
                    sub_total numeric(18,2) NOT NULL DEFAULT 0,
                    discount numeric(18,2) NOT NULL DEFAULT 0,
                    tax numeric(18,2) NOT NULL DEFAULT 0,
                    total_amount numeric(18,2) NOT NULL DEFAULT 0,
                    paid_amount numeric(18,2) NOT NULL DEFAULT 0,
                    remaining_balance numeric(18,2) NOT NULL DEFAULT 0,
                    payment_method integer,
                    is_stock_deducted boolean NOT NULL DEFAULT false,
                    closed_date timestamp without time zone,
                    notes text,
                    user_id bigint,
                    user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["job_card_services"] = @"
                CREATE TABLE IF NOT EXISTS job_card_services (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    job_card_id integer NOT NULL,
                    workshop_service_id integer,
                    service_name varchar(150) NOT NULL,
                    category varchar(100) DEFAULT 'ميكانيكا',
                    price numeric(18,2) NOT NULL DEFAULT 0,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["job_card_products"] = @"
                CREATE TABLE IF NOT EXISTS job_card_products (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    job_card_id integer NOT NULL,
                    product_id integer NOT NULL,
                    product_name varchar(150) NOT NULL,
                    product_sku varchar(100) NOT NULL,
                    unit varchar(50) DEFAULT 'قطعة',
                    quantity numeric(18,2) NOT NULL DEFAULT 1,
                    unit_price numeric(18,2) NOT NULL DEFAULT 0,
                    cost_price numeric(18,2) NOT NULL DEFAULT 0,
                    total_price numeric(18,2) NOT NULL DEFAULT 0,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["purchases"] = @"
                CREATE TABLE IF NOT EXISTS purchases (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    invoice_number varchar(100) NOT NULL,
                    purchase_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    supplier_id integer NOT NULL,
                    sub_total numeric(18,2) NOT NULL DEFAULT 0,
                    tax numeric(18,2) NOT NULL DEFAULT 0,
                    total_amount numeric(18,2) NOT NULL DEFAULT 0,
                    paid_amount numeric(18,2) NOT NULL DEFAULT 0,
                    remaining_balance numeric(18,2) NOT NULL DEFAULT 0,
                    payment_type integer NOT NULL DEFAULT 1,
                    financial_account_id integer,
                    invoice_image_url varchar(500),
                    notes text,
                    created_by_user_id bigint,
                    created_by_user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["purchase_items"] = @"
                CREATE TABLE IF NOT EXISTS purchase_items (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    purchase_id integer NOT NULL,
                    product_id integer NOT NULL,
                    quantity numeric(18,2) NOT NULL DEFAULT 0,
                    unit_cost numeric(18,2) NOT NULL DEFAULT 0,
                    total_cost numeric(18,2) NOT NULL DEFAULT 0,
                    unit_price numeric(18,2) DEFAULT 0,
                    total_price numeric(18,2) DEFAULT 0,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["expenses"] = @"
                CREATE TABLE IF NOT EXISTS expenses (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    expense_type integer NOT NULL DEFAULT 1,
                    amount numeric(18,2) NOT NULL DEFAULT 0,
                    expense_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    payment_method integer NOT NULL DEFAULT 1,
                    supplier_id integer,
                    supplier_name varchar(150),
                    invoice_number varchar(100),
                    financial_account_id integer,
                    notes text,
                    receipt_attachment_path varchar(500),
                    is_recurring boolean NOT NULL DEFAULT false,
                    product_id integer,
                    purchased_quantity numeric(18,2),
                    unit_cost numeric(18,2),
                    user_id bigint,
                    user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["workshop_services"] = @"
                CREATE TABLE IF NOT EXISTS workshop_services (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    name varchar(150) NOT NULL,
                    category varchar(100) NOT NULL DEFAULT 'ميكانيكا',
                    price numeric(18,2) NOT NULL DEFAULT 0,
                    estimated_duration_minutes integer NOT NULL DEFAULT 30,
                    description text,
                    is_active boolean NOT NULL DEFAULT true,
                    repeat_interval_months integer,
                    repeat_interval_km integer,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["workshop_service_consumptions"] = @"
                CREATE TABLE IF NOT EXISTS workshop_service_consumptions (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    workshop_service_id integer NOT NULL,
                    product_id integer NOT NULL,
                    quantity numeric(18,2) NOT NULL DEFAULT 1,
                    notes text,
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );",

            ["stock_movements"] = @"
                CREATE TABLE IF NOT EXISTS stock_movements (
                    id serial PRIMARY KEY,
                    branch_id integer,
                    product_id integer NOT NULL,
                    movement_type integer NOT NULL DEFAULT 1,
                    quantity numeric(18,2) NOT NULL DEFAULT 0,
                    quantity_before numeric(18,2) NOT NULL DEFAULT 0,
                    quantity_after numeric(18,2) NOT NULL DEFAULT 0,
                    unit_price numeric(18,2),
                    cost_price numeric(18,2),
                    reference varchar(150),
                    notes text,
                    movement_date timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    user_id bigint,
                    user_name varchar(100),
                    insert_user_code text,
                    insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
                    update_user_code text,
                    last_update timestamp without time zone,
                    is_deleted boolean DEFAULT false,
                    delete_user_code text,
                    delete_date timestamp without time zone
                );"
        };

        foreach (var (tableName, tableSql) in tables)
        {
            await ExecuteSqlSafeAsync(context, tableSql, $"Create table {tableName}");
        }

        // 3. Ensure all columns exist on tables (one by one, isolated)
        var columnAlterations = new[]
        {
            // lookup_values
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS color_code varchar(20);",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS label_ar varchar(150) DEFAULT '';",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS label_en varchar(150);",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS is_default boolean DEFAULT false;",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS sort_order integer DEFAULT 0;",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS is_active boolean DEFAULT true;",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS value varchar(100) DEFAULT '';",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS lookup_type_id integer;",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS branch_id integer;",
            "ALTER TABLE IF EXISTS lookup_values ADD COLUMN IF NOT EXISTS is_deleted boolean DEFAULT false;",

            // lookup_types
            "ALTER TABLE IF EXISTS lookup_types ADD COLUMN IF NOT EXISTS code varchar(100) DEFAULT '';",
            "ALTER TABLE IF EXISTS lookup_types ADD COLUMN IF NOT EXISTS name_ar varchar(150) DEFAULT '';",
            "ALTER TABLE IF EXISTS lookup_types ADD COLUMN IF NOT EXISTS name_en varchar(150) DEFAULT '';",
            "ALTER TABLE IF EXISTS lookup_types ADD COLUMN IF NOT EXISTS description varchar(300);",
            "ALTER TABLE IF EXISTS lookup_types ADD COLUMN IF NOT EXISTS is_system boolean DEFAULT true;",
            "ALTER TABLE IF EXISTS lookup_types ADD COLUMN IF NOT EXISTS branch_id integer;",

            // employees
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS user_id bigint;",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS salary_type integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS base_salary numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS commission_rate numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS national_id varchar(50);",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS job_title varchar(100) DEFAULT 'فني صيانة';",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS hire_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP;",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS phone varchar(50);",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS is_active boolean DEFAULT true;",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS notes text;",
            "ALTER TABLE IF EXISTS employees ADD COLUMN IF NOT EXISTS branch_id integer;",

            // payrolls
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS salary_type integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS days_worked integer DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS daily_rate numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS base_salary numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS bonus_amount numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS commission_amount numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS deductions_amount numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS advances_amount numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS net_salary numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS is_paid boolean DEFAULT false;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS payment_method integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS payment_date timestamp without time zone;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS expense_id integer;",
            "ALTER TABLE IF EXISTS payrolls ADD COLUMN IF NOT EXISTS notes text;",

            // employee_attendances
            "ALTER TABLE IF EXISTS employee_attendances ADD COLUMN IF NOT EXISTS check_in_time varchar(20);",
            "ALTER TABLE IF EXISTS employee_attendances ADD COLUMN IF NOT EXISTS check_out_time varchar(20);",
            "ALTER TABLE IF EXISTS employee_attendances ADD COLUMN IF NOT EXISTS status integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS employee_attendances ADD COLUMN IF NOT EXISTS notes text;",

            // clients
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS second_phone varchar(50);",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS national_id varchar(50);",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS car_plate varchar(50);",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS car_model varchar(100);",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS address varchar(255);",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS notes text;",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS type integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS credit_limit numeric(18,2);",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS source_lookup_id integer;",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS preferred_contact_method varchar(50) DEFAULT 'phone';",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS accepts_messages boolean DEFAULT true;",
            "ALTER TABLE IF EXISTS clients ADD COLUMN IF NOT EXISTS current_balance numeric(18,2) DEFAULT 0;",

            // vehicles
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS plate_number varchar(50);",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS brand varchar(100);",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS brand_lookup_id integer;",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS model varchar(100);",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS year integer;",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS color varchar(50);",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS color_lookup_id integer;",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS vin varchar(100);",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS current_mileage integer DEFAULT 0;",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS fuel_type varchar(50);",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS fuel_type_lookup_id integer;",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS notes text;",
            "ALTER TABLE IF EXISTS vehicles ADD COLUMN IF NOT EXISTS is_active boolean DEFAULT true;",

            // client_tags
            "ALTER TABLE IF EXISTS client_tags ADD COLUMN IF NOT EXISTS tag_lookup_value_id integer;",
            "ALTER TABLE IF EXISTS client_tags ADD COLUMN IF NOT EXISTS tag_name varchar(50);",

            // bays
            "ALTER TABLE IF EXISTS bays ADD COLUMN IF NOT EXISTS bay_type_lookup_id integer;",
            "ALTER TABLE IF EXISTS bays ADD COLUMN IF NOT EXISTS sort_order integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS bays ADD COLUMN IF NOT EXISTS notes text;",
            "ALTER TABLE IF EXISTS bays ADD COLUMN IF NOT EXISTS is_active boolean DEFAULT true;",

            // bookings
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS booking_number varchar(100);",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS vehicle_id integer;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS technician_employee_id integer;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS service_type text;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS job_card_id integer;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS converted_job_card_id integer;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS customer_notes text;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS duration_minutes integer DEFAULT 30;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS status integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS source integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS bookings ADD COLUMN IF NOT EXISTS notes text;",

            // outbox_events
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS payload_json text;",
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS status varchar(50) DEFAULT 'Pending';",
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS processed_at timestamp without time zone;",
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS error_message text;",
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS retry_count integer DEFAULT 0;",
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS branch_id integer;",
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS is_deleted boolean DEFAULT false;",
            "ALTER TABLE IF EXISTS outbox_events ADD COLUMN IF NOT EXISTS insert_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP;",

            // booking_services
            "ALTER TABLE IF EXISTS booking_services ADD COLUMN IF NOT EXISTS price numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS booking_services ADD COLUMN IF NOT EXISTS estimated_duration_minutes integer DEFAULT 30;",

            // working_hours_configs
            "ALTER TABLE IF EXISTS working_hours_configs ADD COLUMN IF NOT EXISTS day_name varchar(50) DEFAULT '';",
            "ALTER TABLE IF EXISTS working_hours_configs ADD COLUMN IF NOT EXISTS is_working_day boolean DEFAULT true;",
            "ALTER TABLE IF EXISTS working_hours_configs ADD COLUMN IF NOT EXISTS open_time interval DEFAULT '09:00:00';",
            "ALTER TABLE IF EXISTS working_hours_configs ADD COLUMN IF NOT EXISTS close_time interval DEFAULT '21:00:00';",
            "ALTER TABLE IF EXISTS working_hours_configs ADD COLUMN IF NOT EXISTS lunch_break_start interval;",
            "ALTER TABLE IF EXISTS working_hours_configs ADD COLUMN IF NOT EXISTS lunch_break_end interval;",
            "ALTER TABLE IF EXISTS working_hours_configs ADD COLUMN IF NOT EXISTS slot_duration_minutes integer DEFAULT 30;",

            // holiday_dates
            "ALTER TABLE IF EXISTS holiday_dates ADD COLUMN IF NOT EXISTS name varchar(200) DEFAULT '';",
            "ALTER TABLE IF EXISTS holiday_dates ADD COLUMN IF NOT EXISTS is_recurring boolean DEFAULT false;",
            "ALTER TABLE IF EXISTS holiday_dates ADD COLUMN IF NOT EXISTS notes varchar(500);",

            // follow_up_tasks
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS client_id integer;",
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS job_card_id integer;",
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS title varchar(200) DEFAULT '';",
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS due_date timestamp without time zone;",
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS assigned_user_id bigint;",
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS status integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS notes text;",
            "ALTER TABLE IF EXISTS follow_up_tasks ADD COLUMN IF NOT EXISTS completed_at timestamp without time zone;",

            // service_reminders
            "ALTER TABLE IF EXISTS service_reminders ADD COLUMN IF NOT EXISTS contact_notes varchar(500);",
            "ALTER TABLE IF EXISTS service_reminders ADD COLUMN IF NOT EXISTS source_job_card_id integer;",
            "ALTER TABLE IF EXISTS service_reminders ADD COLUMN IF NOT EXISTS contact_outcome_lookup_id integer;",
            "ALTER TABLE IF EXISTS service_reminders ADD COLUMN IF NOT EXISTS contacted_at timestamp without time zone;",
            "ALTER TABLE IF EXISTS service_reminders ADD COLUMN IF NOT EXISTS converted_to_booking_id integer;",

            // job_cards
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS client_id integer;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS vehicle_id integer;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS customer_name varchar(150);",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS customer_phone varchar(50);",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS car_plate varchar(50);",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS car_model varchar(100);",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS odometer integer;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS sub_total numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS discount numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS tax numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS total_amount numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS paid_amount numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS remaining_balance numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS payment_method integer;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS is_stock_deducted boolean DEFAULT false;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS closed_date timestamp without time zone;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS user_id bigint;",
            "ALTER TABLE IF EXISTS job_cards ADD COLUMN IF NOT EXISTS user_name varchar(100);",

            // job_card_services
            "ALTER TABLE IF EXISTS job_card_services ADD COLUMN IF NOT EXISTS workshop_service_id integer;",
            "ALTER TABLE IF EXISTS job_card_services ADD COLUMN IF NOT EXISTS category varchar(100) DEFAULT 'ميكانيكا';",

            // job_card_products
            "ALTER TABLE IF EXISTS job_card_products ADD COLUMN IF NOT EXISTS product_sku varchar(100);",
            "ALTER TABLE IF EXISTS job_card_products ADD COLUMN IF NOT EXISTS unit varchar(50) DEFAULT 'قطعة';",
            "ALTER TABLE IF EXISTS job_card_products ADD COLUMN IF NOT EXISTS cost_price numeric(18,2) DEFAULT 0;",

            // job_card_payments
            "ALTER TABLE IF EXISTS job_card_payments ADD COLUMN IF NOT EXISTS user_id bigint;",
            "ALTER TABLE IF EXISTS job_card_payments ADD COLUMN IF NOT EXISTS user_name varchar(100);",
            "ALTER TABLE IF EXISTS job_card_payments ADD COLUMN IF NOT EXISTS reference varchar(100);",
            "ALTER TABLE IF EXISTS job_card_payments ADD COLUMN IF NOT EXISTS notes varchar(500);",
            "ALTER TABLE IF EXISTS job_card_payments ADD COLUMN IF NOT EXISTS financial_account_id integer;",

            // client_payments
            "ALTER TABLE IF EXISTS client_payments ADD COLUMN IF NOT EXISTS reference varchar(100);",
            "ALTER TABLE IF EXISTS client_payments ADD COLUMN IF NOT EXISTS notes varchar(500);",
            "ALTER TABLE IF EXISTS client_payments ADD COLUMN IF NOT EXISTS created_by_user_name varchar(100);",
            "ALTER TABLE IF EXISTS client_payments ADD COLUMN IF NOT EXISTS financial_account_id integer;",
            "ALTER TABLE IF EXISTS client_payments ADD COLUMN IF NOT EXISTS job_card_id integer;",

            // supplier_payments
            "ALTER TABLE IF EXISTS supplier_payments ADD COLUMN IF NOT EXISTS reference varchar(100);",
            "ALTER TABLE IF EXISTS supplier_payments ADD COLUMN IF NOT EXISTS notes varchar(500);",
            "ALTER TABLE IF EXISTS supplier_payments ADD COLUMN IF NOT EXISTS created_by_user_name varchar(100);",
            "ALTER TABLE IF EXISTS supplier_payments ADD COLUMN IF NOT EXISTS financial_account_id integer;",
            "ALTER TABLE IF EXISTS supplier_payments ADD COLUMN IF NOT EXISTS purchase_id integer;",

            // product_returns
            "ALTER TABLE IF EXISTS product_returns ADD COLUMN IF NOT EXISTS original_purchase_id integer;",
            "ALTER TABLE IF EXISTS product_returns ADD COLUMN IF NOT EXISTS original_job_card_id integer;",
            "ALTER TABLE IF EXISTS product_returns ADD COLUMN IF NOT EXISTS financial_account_id integer;",
            "ALTER TABLE IF EXISTS product_returns ADD COLUMN IF NOT EXISTS created_by_user_name varchar(100);",
            "ALTER TABLE IF EXISTS product_returns ADD COLUMN IF NOT EXISTS reason text;",

            // estimates
            "ALTER TABLE IF EXISTS estimates ADD COLUMN IF NOT EXISTS reject_reason text;",
            "ALTER TABLE IF EXISTS estimates ADD COLUMN IF NOT EXISTS converted_to_job_card_id integer;",
            "ALTER TABLE IF EXISTS estimates ADD COLUMN IF NOT EXISTS user_id bigint;",
            "ALTER TABLE IF EXISTS estimates ADD COLUMN IF NOT EXISTS user_name varchar(100);",

            // estimate_services
            "ALTER TABLE IF EXISTS estimate_services ADD COLUMN IF NOT EXISTS workshop_service_id integer;",
            "ALTER TABLE IF EXISTS estimate_services ADD COLUMN IF NOT EXISTS category varchar(100) DEFAULT 'ميكانيكا';",

            // estimate_products
            "ALTER TABLE IF EXISTS estimate_products ADD COLUMN IF NOT EXISTS product_sku varchar(100);",
            "ALTER TABLE IF EXISTS estimate_products ADD COLUMN IF NOT EXISTS unit varchar(50) DEFAULT 'قطعة';",
            "ALTER TABLE IF EXISTS estimate_products ADD COLUMN IF NOT EXISTS cost_price numeric(18,2) DEFAULT 0;",

            // suppliers
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS company_name varchar(150);",
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS contact_name varchar(150);",
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS phone varchar(50);",
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS email varchar(100);",
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS tax_number varchar(50);",
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS address text;",
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS notes text;",
            "ALTER TABLE IF EXISTS suppliers ADD COLUMN IF NOT EXISTS current_balance numeric(18,2) DEFAULT 0;",

            // purchases
            "ALTER TABLE IF EXISTS purchases ADD COLUMN IF NOT EXISTS purchase_date timestamp without time zone DEFAULT CURRENT_TIMESTAMP;",
            "ALTER TABLE IF EXISTS purchases ADD COLUMN IF NOT EXISTS financial_account_id integer;",
            "ALTER TABLE IF EXISTS purchases ADD COLUMN IF NOT EXISTS payment_type integer DEFAULT 1;",
            "ALTER TABLE IF EXISTS purchases ADD COLUMN IF NOT EXISTS invoice_image_url varchar(500);",
            "ALTER TABLE IF EXISTS purchases ADD COLUMN IF NOT EXISTS created_by_user_id bigint;",
            "ALTER TABLE IF EXISTS purchases ADD COLUMN IF NOT EXISTS created_by_user_name varchar(100);",
            "ALTER TABLE IF EXISTS purchases ADD COLUMN IF NOT EXISTS remaining_balance numeric(18,2) DEFAULT 0;",

            // purchase_items
            "ALTER TABLE IF EXISTS purchase_items ADD COLUMN IF NOT EXISTS unit_cost numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS purchase_items ADD COLUMN IF NOT EXISTS total_cost numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS purchase_items ADD COLUMN IF NOT EXISTS unit_price numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS purchase_items ADD COLUMN IF NOT EXISTS total_price numeric(18,2) DEFAULT 0;",

            // expenses
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS financial_account_id integer;",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS supplier_name varchar(150);",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS invoice_number varchar(100);",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS receipt_attachment_path varchar(500);",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS is_recurring boolean DEFAULT false;",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS product_id integer;",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS purchased_quantity numeric(18,2);",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS unit_cost numeric(18,2);",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS user_id bigint;",
            "ALTER TABLE IF EXISTS expenses ADD COLUMN IF NOT EXISTS user_name varchar(100);",

            // workshop_services
            "ALTER TABLE IF EXISTS workshop_services ADD COLUMN IF NOT EXISTS repeat_interval_months integer;",
            "ALTER TABLE IF EXISTS workshop_services ADD COLUMN IF NOT EXISTS repeat_interval_km integer;",

            // products
            "ALTER TABLE IF EXISTS products ADD COLUMN IF NOT EXISTS unit varchar(50) DEFAULT 'قطعة';",
            "ALTER TABLE IF EXISTS products ADD COLUMN IF NOT EXISTS current_quantity numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS products ADD COLUMN IF NOT EXISTS min_quantity numeric(18,2) DEFAULT 5;",
            "ALTER TABLE IF EXISTS products ADD COLUMN IF NOT EXISTS purchase_price numeric(18,2) DEFAULT 0;",
            "ALTER TABLE IF EXISTS products ADD COLUMN IF NOT EXISTS asset_value numeric(18,2) DEFAULT 0;",

            // Backfill label_ar on lookup_values if empty
            "UPDATE lookup_values SET label_ar = value WHERE label_ar IS NULL OR label_ar = '';"
        };

        foreach (var alteration in columnAlterations)
        {
            await ExecuteSqlSafeAsync(context, alteration, alteration.Length > 60 ? alteration[..60] : alteration);
        }

        // Backfill suppliers company_name if legacy name column exists
        await ExecuteSqlSafeAsync(context, @"
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'suppliers' AND column_name = 'name') 
                   AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'suppliers' AND column_name = 'company_name') THEN
                    UPDATE suppliers SET company_name = name WHERE (company_name IS NULL OR company_name = '') AND name IS NOT NULL;
                END IF;
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'lookup_types' AND column_name = 'name') THEN
                    UPDATE lookup_types SET name = name_ar WHERE (name IS NULL OR name = '') AND name_ar IS NOT NULL;
                END IF;
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'job_card_id') 
                   AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'converted_job_card_id') THEN
                    UPDATE bookings SET converted_job_card_id = job_card_id WHERE converted_job_card_id IS NULL AND job_card_id IS NOT NULL;
                END IF;
                IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'outbox_events' AND column_name = 'payload') 
                   AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'outbox_events' AND column_name = 'payload_json') THEN
                    UPDATE outbox_events SET payload_json = payload WHERE (payload_json IS NULL OR payload_json = '') AND payload IS NOT NULL;
                END IF;
            END $$;", "Backfill legacy columns");

        // Clean legacy / compass pages safely
        await ExecuteSqlSafeAsync(context, @"
            UPDATE pages 
            SET is_deleted = true 
            WHERE path ILIKE '%compass%' 
               OR path ILIKE '%entry-request%' 
               OR path ILIKE '%exit-request%' 
               OR path ILIKE '%department%' 
               OR path ILIKE '%product-state%' 
               OR path ILIKE '%approval-config%' 
               OR path ILIKE '%acceptance%' 
               OR path ILIKE '%untracked%' 
               OR path ILIKE '%package%' 
               OR path ILIKE '%orders%';
        ", "Clean legacy pages");

        // 4. Reset sequences for all tables
        await SyncPostgresSequencesAsync(context);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("[DatabaseSchemaSynchronizer] PostgreSQL schema synchronization finished successfully.");
        Console.ResetColor();
    }

    private static async Task EnsureSqlServerSchemaAsync(RepositoryContext context)
    {
        Console.WriteLine("[DatabaseSchemaSynchronizer] Synchronizing SQL Server schema...");

        // Ensure key columns exist in SQL Server
        var sqlServerAlterations = new[]
        {
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('lookup_values') AND name = 'color_code') ALTER TABLE lookup_values ADD color_code nvarchar(20) NULL;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('lookup_values') AND name = 'label_ar') ALTER TABLE lookup_values ADD label_ar nvarchar(150) NOT NULL DEFAULT '';",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('lookup_values') AND name = 'label_en') ALTER TABLE lookup_values ADD label_en nvarchar(150) NULL;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('lookup_values') AND name = 'is_default') ALTER TABLE lookup_values ADD is_default bit NOT NULL DEFAULT 0;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('lookup_values') AND name = 'sort_order') ALTER TABLE lookup_values ADD sort_order int NOT NULL DEFAULT 0;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('employees') AND name = 'base_salary') ALTER TABLE employees ADD base_salary decimal(18,2) NOT NULL DEFAULT 0;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('employees') AND name = 'commission_rate') ALTER TABLE employees ADD commission_rate decimal(18,2) NOT NULL DEFAULT 0;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('employees') AND name = 'national_id') ALTER TABLE employees ADD national_id nvarchar(50) NULL;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('payrolls') AND name = 'base_salary') ALTER TABLE payrolls ADD base_salary decimal(18,2) NOT NULL DEFAULT 0;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('bays') AND name = 'bay_type_lookup_id') ALTER TABLE bays ADD bay_type_lookup_id int NULL;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('vehicles') AND name = 'color_lookup_id') ALTER TABLE vehicles ADD color_lookup_id int NULL;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('vehicles') AND name = 'brand_lookup_id') ALTER TABLE vehicles ADD brand_lookup_id int NULL;",
            "IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('clients') AND name = 'source_lookup_id') ALTER TABLE clients ADD source_lookup_id int NULL;"
        };

        foreach (var sql in sqlServerAlterations)
        {
            await ExecuteSqlSafeAsync(context, sql, "SQL Server Column Check");
        }
    }

    public static async Task SyncPostgresSequencesAsync(RepositoryContext context)
    {
        if (!context.Database.IsNpgsql()) return;

        var tables = new[]
        {
            "branches", "users", "pages", "categories", "products",
            "workshop_services", "workshop_service_consumptions", "bays",
            "employees", "employee_attendances", "payrolls", "suppliers",
            "financial_accounts", "daily_closings", "month_closings",
            "clients", "vehicles", "bookings", "booking_services",
            "job_cards", "job_card_services", "job_card_products", "job_card_payments",
            "client_payments", "supplier_payments", "product_returns", "product_return_items",
            "estimates", "estimate_services", "estimate_products", "service_reminders", "expenses",
            "lookup_types", "lookup_values", "client_tags", "working_hours_configs", "holiday_dates", "follow_up_tasks"
        };

        foreach (var tbl in tables)
        {
            try
            {
                var sql = $"SELECT setval(pg_get_serial_sequence('{tbl}', 'id'), COALESCE((SELECT MAX(id) FROM {tbl}), 1));";
                await context.Database.ExecuteSqlRawAsync(sql);
            }
            catch
            {
                // Sequence might not exist or table is empty - safe to ignore
            }
        }
    }

    public static async Task AutoSyncAllEntitiesAsync(RepositoryContext context)
    {
        if (!context.Database.IsNpgsql() && !context.Database.IsSqlServer()) return;

        try
        {
            var entityTypes = context.Model.GetEntityTypes();
            foreach (var entityType in entityTypes)
            {
                var tableName = entityType.GetTableName();
                if (string.IsNullOrEmpty(tableName)) continue;

                var schema = entityType.GetSchema();
                var storeObject = Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(tableName, schema);

                foreach (var property in entityType.GetProperties())
                {
                    var columnName = property.GetColumnName(storeObject);
                    if (string.IsNullOrEmpty(columnName) || columnName.Equals("id", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;

                    if (context.Database.IsNpgsql())
                    {
                        string sqlType = "text";
                        if (clrType == typeof(int)) sqlType = "integer";
                        else if (clrType == typeof(long)) sqlType = "bigint";
                        else if (clrType == typeof(decimal)) sqlType = "numeric(18,2)";
                        else if (clrType == typeof(double) || clrType == typeof(float)) sqlType = "double precision";
                        else if (clrType == typeof(bool)) sqlType = "boolean DEFAULT false";
                        else if (clrType == typeof(DateTime)) sqlType = "timestamp without time zone";
                        else if (clrType == typeof(TimeSpan)) sqlType = "interval";
                        else if (clrType.IsEnum) sqlType = "integer DEFAULT 0";

                        var sql = $"ALTER TABLE IF EXISTS \"{tableName}\" ADD COLUMN IF NOT EXISTS \"{columnName}\" {sqlType};";
                        await ExecuteSqlSafeAsync(context, sql, $"{tableName}.{columnName}");
                    }
                    else if (context.Database.IsSqlServer())
                    {
                        string sqlType = "nvarchar(max)";
                        if (clrType == typeof(int)) sqlType = "int";
                        else if (clrType == typeof(long)) sqlType = "bigint";
                        else if (clrType == typeof(decimal)) sqlType = "decimal(18,2)";
                        else if (clrType == typeof(double) || clrType == typeof(float)) sqlType = "float";
                        else if (clrType == typeof(bool)) sqlType = "bit DEFAULT 0";
                        else if (clrType == typeof(DateTime)) sqlType = "datetime2";
                        else if (clrType == typeof(TimeSpan)) sqlType = "time";
                        else if (clrType.IsEnum) sqlType = "int DEFAULT 0";

                        var sql = $"IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('{tableName}') AND name = '{columnName}') ALTER TABLE [{tableName}] ADD [{columnName}] {sqlType} NULL;";
                        await ExecuteSqlSafeAsync(context, sql, $"{tableName}.{columnName}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"[AutoSyncAllEntitiesAsync Warning]: {ex.Message}");
            Console.ResetColor();
        }
    }
}
