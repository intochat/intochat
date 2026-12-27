import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';

final class IcMasterDetail extends StatelessWidget {
  const IcMasterDetail({
    super.key,
    required this.master,
    required this.detail,
    this.masterWidth = 340,
    this.searchKey,
    this.searchValue,
    this.searchPlaceholder,
    this.onSearch,
  });

  final List<Widget> master;
  final List<Widget> detail;
  final double masterWidth;
  final String? searchKey;
  final String? searchValue;
  final String? searchPlaceholder;
  final ValueChanged<String>? onSearch;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (ctx, constraints) {
        final compact = constraints.maxWidth < 720;
        final masterPane = Container(
          width: compact ? null : masterWidth,
          decoration: BoxDecoration(
            color: t.colors.rail,
            border: compact
                ? Border(bottom: BorderSide(color: t.colors.border))
                : Border(right: BorderSide(color: t.colors.border)),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (onSearch != null)
                Padding(
                  padding: EdgeInsets.fromLTRB(
                    t.space.p12,
                    t.space.p12,
                    t.space.p12,
                    t.space.p8,
                  ),
                  child: IcTextBox(
                    semanticsId: searchKey,
                    kind: IcTextBoxKind.search,
                    value: searchValue,
                    placeholder: searchPlaceholder ?? 'Search…',
                    onChanged: onSearch,
                    onSubmitted: onSearch,
                  ),
                ),
              Expanded(
                child: ListView(
                  padding: EdgeInsets.all(t.space.p10),
                  children: [
                    for (final item in master)
                      Padding(
                        padding: EdgeInsets.only(bottom: t.space.p6),
                        child: item,
                      ),
                  ],
                ),
              ),
            ],
          ),
        );

        final detailPane = ColoredBox(
          color: t.colors.canvas,
          child: ListView(
            padding: EdgeInsets.all(t.space.p24),
            children: [
              for (final item in detail)
                Padding(
                  padding: EdgeInsets.only(bottom: t.space.p14),
                  child: item,
                ),
            ],
          ),
        );

        if (compact) {
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              SizedBox(height: 260, child: masterPane),
              Expanded(child: detailPane),
            ],
          );
        }
        return Row(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            masterPane,
            Expanded(child: detailPane),
          ],
        );
      },
    );
  }
}
