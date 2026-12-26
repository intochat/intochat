import 'package:flutter/widgets.dart';

import '../../core/design/ic_palette.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_data_table.dart';
import '../../core/kit/ic_panel.dart';
import '../../core/kit/ic_status.dart';
import '../../core/kit/ic_text_box.dart';

final class GridCraftStudioScreen extends StatefulWidget {
  const GridCraftStudioScreen({super.key});

  @override
  State<GridCraftStudioScreen> createState() => _GridCraftStudioScreenState();
}

final class _GridCraftStudioScreenState extends State<GridCraftStudioScreen> {
  final TextEditingController _formula = TextEditingController(text: '=SUM(B2:B4)');
  String _status = 'Workbook ready';

  @override
  void dispose() {
    _formula.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Padding(
      padding: EdgeInsets.all(t.space.p16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p12,
        children: [
          IcPanel(
            title: 'Formula Bar',
            child: Row(
              spacing: t.space.p10,
              children: [
                Expanded(
                  child: IcTextBox(
                    semanticsId: 'gridcraft/textbox:formula',
                    controller: _formula,
                    placeholder: '=SUM(B2:B4)',
                    onSubmitted: (v) => setState(() => _status = 'Evaluated $v'),
                  ),
                ),
                IcButton(
                  label: 'Recalculate',
                  icon: 'check',
                  tone: IcButtonTone.primary,
                  onPressed: () =>
                      setState(() => _status = 'Evaluated ${_formula.text}'),
                ),
              ],
            ),
          ),
          const Expanded(
            child: SingleChildScrollView(
              child: IcDataTable(
                title: 'Sheet 1',
                columns: ['Item', 'Q1 Revenue', 'Margin', 'Status'],
                rows: [
                  ['Starter', '12,400', '78%', 'Verified'],
                  ['Team', '38,900', '82%', 'Verified'],
                  ['Enterprise', '64,200', '85%', 'Verified'],
                ],
              ),
            ),
          ),
          Align(
            alignment: Alignment.centerLeft,
            child: IcStatusPill(label: _status, tone: IcStatusTone.done),
          ),
        ],
      ),
    );
  }
}
