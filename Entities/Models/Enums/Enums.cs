namespace Entities.Models.Enums;

public enum UserRole
{
    SuperAdmin = 0,
    Admin = 1,
    Employee = 2,
    Supervisor = 3,
    Manager = 4,
    Cashier = 5,
    Storekeeper = 6,
    HR = 7,
    Receptionist = 8
}

public enum InventoryType
{
    Purchased = 1,
    Owned = 2
}

public enum StockMovementType
{
    PurchaseIn = 1,        // شراء وتوريد بضاعة
    SaleOut = 2,           // صرف مبيعات (أمر شغل أو نقطة بيع)
    SupplierReturnOut = 5, // مرتجع لمورد (صادر)
    CustomerReturnIn = 6,  // مرتجع من عميل (وارد)
    DamageOut = 7          // تكهين / تالف (صادر)
}

public enum TransactionType
{
    StockIn = 1,
    StockOut = 2,
    Audit = 3
}

public enum RequestStatus
{
    Pending = 1,
    SupervisorApproved = 2,
    ManagerApproved = 3,
    Rejected = 4,
    Approved = 5
}

public enum RequestType
{
    Entry = 1,
    Exit = 2
}

public enum WorkflowRole
{
    Requester = 1,
    Reviewer = 2,
    Approver = 3
}

public enum NotificationType
{
    Info = 1,
    Warning = 2,
    ExitRequest = 3,
    StockAlert = 4,
    EntryRequest = 5
}

public enum ProductItemStatus
{
    InStock = 1,
    Exited = 2,
    Damaged = 3,
    InMaintenance = 4,
    ReturnedToSupplier = 5
}

public enum JobCardStatus
{
    Open = 1,      // قيد التنفيذ / مفتوح
    Done = 2,      // تم الانتهاء من العمل
    Paid = 3,      // مدفوع ومغلق
    Cancelled = 4  // ملغي
}

public enum PaymentMethod
{
    Cash = 1,          // نقدي (كاش)
    Card = 2,          // بطاقة بنكية (فيزا / ماستركارد)
    InstaPay = 3,      // إنستاباي / محفظة إلكترونية
    BankTransfer = 4,  // تحويل بنكي
    Other = 5          // أخرى
}

public enum ExpenseType
{
    Water = 1,            // مياه
    Electricity = 2,      // كهرباء
    Rent = 3,             // إيجار الورشة
    Internet = 4,         // إنترنت واتصالات
    SupplierPurchase = 5, // مشتريات بضاعة وقطع غيار
    Salaries = 6,         // رواتب عمال وموظفين
    Maintenance = 7,      // صيانة معدات الورشة
    Other = 8             // مصاريف ونثريات أخرى
}

public enum AttendanceStatus
{
    Present = 1,   // حاضر
    Absent = 2,    // غائب
    Late = 3,      // متأخر
    OnLeave = 4,   // إجازة
    PaidLeave = 5,
    UnpaidLeave = 6,
    Holiday = 7,
    RestDay = 8
}

public enum FinancialAccountType
{
    CashBox = 1,        // الخزينة النقدية (الكاش)
    BankAccount = 2,    // حساب بنكي
    InstaPay = 3,       // محفظة إنستاباي
    DigitalWallet = 4   // محفظة إلكترونية
}

public enum FinancialTransactionType
{
    Income = 1,      // إيراد / تحصيل
    Expense = 2,     // مصروف / سداد
    Transfer = 3,    // تحويل بين الحسابات
    Adjustment = 4   // تسوية عجز أو زيادة
}

public enum PurchasePaymentType
{
    PaidNow = 1,    // مسدد فوري
    OnCredit = 2,   // آجل بالكامل
    Partial = 3     // دفع جزئي
}

public enum ProductReturnType
{
    SupplierReturn = 1, // مرتجع لمورد
    ClientReturn = 2    // مرتجع من عميل
}

public enum RefundMethod
{
    AccountBalance = 1, // تسوية رصيد بالحساب
    CashRefund = 2      // استرداد نقدي من الخزينة
}

public enum DamageReason
{
    Expired = 1,              // منتهي الصلاحية
    BrokenInStorage = 2,      // كسر أو تلف أثناء التخزين
    BrokenInHandling = 3,     // كسر أثناء النقل أو التداول
    DefectiveFromSupplier = 4,// عيب صناعة من المورد
    DefectiveAfterSale = 5,   // تالف بعد البيع / مرتجع هالك
    LostOrMissing = 6,        // فاقد أو مفقود (يتطلب موافقة مدير)
    Other = 7                 // أسباب أخرى
}

public enum DamageDocumentStatus
{
    Draft = 1,      // مسودة
    Posted = 2,     // معتمد ومرحل
    Cancelled = 3   // ملغي (تم عكس القيد)
}

public enum ReturnLineType
{
    Product = 1,    // صنف / قطعة غيار
    Service = 2     // خدمة / مصنعية
}

public enum CashDrawerStatus
{
    Open = 1,   // درج النقدية مفتوح (يوم العمل جاري)
    Closed = 2  // درج النقدية مغلق (يوم العمل مقفل)
}

public enum ClientType
{
    Individual = 1, // أفراد (سيارة خاصة)
    Company = 2     // شركات وأساطيل
}

public enum EstimateStatus
{
    Draft = 1,     // مسودة
    Sent = 2,      // مرسل للعميل
    Approved = 3,  // معتمد / مقبول
    Rejected = 4,  // مرفوض
    Expired = 5    // منتهي الصلاحية
}

public enum ReminderStatus
{
    Pending = 1,   // قيد الانتظار / لم يحن بعد
    Contacted = 2, // تم التواصل مع العميل
    Booked = 3,    // تم الحجز بنجاح
    Dismissed = 4  // تم التجاهل / غير مهتم
}

public enum FollowUpStatus
{
    Open = 1,      // مفتوحة / قيد المتابعة
    Done = 2,      // مكتملة
    Cancelled = 3  // ملغية
}

public enum BookingStatus
{
    Pending = 1,    // قيد التأكيد
    Confirmed = 2,  // مؤكد
    Arrived = 3,    // حضر للورشة
    InProgress = 4, // قيد العمل
    Completed = 5,  // مكتمل
    Cancelled = 6,  // ملغي
    NoShow = 7      // لم يحضر
}

public enum BookingSource
{
    Phone = 1,      // هاتفياً
    WalkIn = 2,     // حضور مباشر
    Online = 3,     // رابط الحجز الإلكتروني
    WhatsApp = 4,   // واتساب
    Other = 5       // أخرى
}

public enum SalaryType
{
    Monthly = 1, // راتب شهري ثابت
    Daily = 2    // يومية (حساب باليوم)
}








