using System;
using System.Collections.Generic;
using System.Xml;

using DbChronicle.Configuration;

namespace DbChronicle.Embedded
{
    /// <summary>
    /// 组件启动必须条件。核心库不包含数据库驱动实现，执行器在工厂方法上单独注入。
    /// </summary>
    public sealed class DbChronicleOptions
    {
        /// <summary>启动配置文件路径（DbchronicleConfig.xml）；相对路径按 DbChronicle 用户目录解析。</summary>
        public string ConfigPath { get; set; }

        /// <summary>
        /// 直接提供已构造好的配置（优先于 <see cref="ConfigPath"/>），
        /// 适合宿主在代码里调整方言 / 路径后交给组件。
        /// <see cref="DbChronicleConfig.BaseDirectory"/> 为空时按 DbChronicle 用户目录补齐。
        /// </summary>
        public DbChronicleConfig Config { get; set; }

        /// <summary>
        /// 外部已读取好的变更单元 XML 列表。非 null 时组件不再扫描 Paths.Migrations 目录，
        /// 直接解析该列表；为 null 时保持原目录加载流程。
        /// </summary>
        public IReadOnlyList<XmlDocument> ChangeUnits { get; set; }

        /// <summary>诊断与执行日志输出。</summary>
        public Action<string> Log { get; set; }
    }
}
