using System;

namespace DbChronicle.Migrations.Executor
{
    /// <summary>
    /// 幂等执行的容错判定。基线可能已包含后续单元引入的对象（历史库快照超前），
    /// 重演时"对象已存在"不应中断升级；数据级冲突（唯一键重复）不得忽略。
    /// </summary>
    internal static class SqlErrorTolerance
    {
        public static bool IsDuplicateObject(Exception exception)
        {
            if (exception == null)
            {
                return false;
            }

            var message = exception.Message ?? "";
            if (message.Length == 0)
            {
                return false;
            }

            // 数据级冲突必须暴露：唯一键/主键数据重复不能当作幂等跳过
            if (message.IndexOf("Duplicate entry", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            if (message.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("Duplicate column name", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("Duplicate key name", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("Duplicate foreign key", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("Duplicate check constraint", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("multiple primary keys", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return message.IndexOf("42701", StringComparison.Ordinal) >= 0
                || message.IndexOf("42P07", StringComparison.Ordinal) >= 0
                || message.IndexOf("42710", StringComparison.Ordinal) >= 0
                || message.IndexOf("42P16", StringComparison.Ordinal) >= 0
                || message.IndexOf("1060", StringComparison.Ordinal) >= 0
                || message.IndexOf("1050", StringComparison.Ordinal) >= 0
                || message.IndexOf("1061", StringComparison.Ordinal) >= 0
                || message.IndexOf("1826", StringComparison.Ordinal) >= 0;
        }
    }
}
