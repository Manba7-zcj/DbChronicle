using System.Collections.Generic;

using DbChronicle.Common.Enums;

namespace DbChronicle.Models.Operations
{
    public sealed class PrimaryKeyOperation : SchemaOperation
    {
        public ObjectAction Action { get; set; }
        public string Name { get; set; }
        public List<string> Columns { get; } = new List<string>();

        /// <summary>删除或替换主键的显式确认（XML 属性 acknowledge="true"），确认后降级为警告。</summary>
        public bool Acknowledge { get; set; }
    }
}